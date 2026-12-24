using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The fiscal request lifecycle (feature 012, T068, T123; research R2, R5, R26): <see cref="FiscalRequestService.NextAsync"/> claims the oldest pending request of a queue (a lease of 30 s on
/// <c>HandedOutAt</c>), <see cref="FiscalRequestService.ResultAsync"/> stores the cloud cashbox's answer and completes the receipt. A double-signed, lost or out-of-order receipt breaks the RKSV
/// chain, so the order, the claim, the idempotence of the result and the conditional completion are tested here, including the races: many workers claiming at once, a result stored twice or at
/// the same time, and many results of one register at once. The service is called in process, as <see cref="FiscalSigningWorker"/> does (its own behaviour is in <c>FiscalSigningWorkerTests</c>);
/// before T123 the same assertions ran over the connector endpoints.
/// </summary>
public sealed class FiscalLifecycleTests : IAsyncLifetime
{
    private readonly KilianFactory _factory = FiscalApi.NewFactory();
    private readonly CapturingLoggerProvider _logs = new();

    public FiscalLifecycleTests()
    {
        _factory.LogProvider = _logs;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _factory.Dispose();
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ helpers

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "fiskaltrust", name));

    /// <summary>A signed response (the start receipt fixture) with its own <c>ftReceiptIdentification</c>.</summary>
    private static string Signed(string identification = "ft1#1", string fixture = "start.response.json", string? cashBox = null)
    {
        var node = JsonNode.Parse(Fixture(fixture))!.AsObject();
        node["ftReceiptIdentification"] = identification;
        if (cashBox is not null)
        {
            node["ftCashBoxIdentification"] = cashBox;
        }

        return node.ToJsonString();
    }

    private static FiscalResultInput Answered(string body, int status = 201) => FiscalResultInput.Answered(status, body);

    private static FiscalResultInput Unreachable(string reason = "timeout") => FiscalResultInput.Unreachable(reason);

    private async Task<FiscalNextOutcome> Next(Guid queueId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FiscalRequestService>().NextAsync(queueId, CancellationToken.None);
    }

    private async Task<FiscalResultOutcome> Post(Guid operationId, FiscalResultInput answer)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FiscalRequestService>().ResultAsync(operationId, answer, CancellationToken.None);
    }

    private async Task Release(Guid operationId, DateTimeOffset claimedAt)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FiscalRequestService>().ReleaseAsync(operationId, claimedAt, CancellationToken.None);
    }

    private async Task<Guid?> NextOperation(Guid queueId) => (await Next(queueId)).Document?.OperationId;

    private async Task<(FiscalReceipt Receipt, FiscalRequest Request)> Load(Guid transactionId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return (await db.FiscalReceipts.AsNoTracking().SingleAsync(r => r.TransactionId == transactionId),
            await db.FiscalRequests.AsNoTracking().SingleAsync(r => r.OperationId == transactionId));
    }

    private async Task<RegisterFiscalState> LoadState(Guid registerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.RegisterFiscalStates.AsNoTracking().SingleAsync(s => s.RegisterId == registerId);
    }

    private static void AssertSame(string expected, string? actual) =>
        Assert.Equal(JsonNode.Parse(expected)!.ToJsonString(), JsonNode.Parse(actual!)!.ToJsonString());

    // ------------------------------------------------------------------ next (the claim)

    [Fact]
    public async Task Next_ForAQueueNoRegisterHas_IsUnknown()
    {
        var outcome = await Next(Guid.NewGuid());

        Assert.False(outcome.QueueKnown);
        Assert.Null(outcome.Document);
    }

    [Fact]
    public async Task Next_WithNothingPending_ClaimsNothing()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");

        var outcome = await Next(register.QueueId);

        Assert.True(outcome.QueueKnown);
        Assert.Null(outcome.Document);
        Assert.Equal(FiscalNextWait.Empty, outcome.Wait);
    }

    [Fact]
    public async Task Next_ClaimsTheOldestPendingRequest_ByNumber_NotByInsertOrder()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var third = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 3);
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var second = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);

        var document = (await Next(register.QueueId)).Document!;

        Assert.Equal(first.OperationId, document.OperationId);
        Assert.Equal("sign", document.Path);
        Assert.Equal(first.Body, document.Body);
        Assert.Equal(register.QueueId, document.QueueId);
        Assert.Equal("normal", document.Mode);
        Assert.Equal(2, document.PendingAfter);
        Assert.NotEqual(second.OperationId, third.OperationId);
    }

    [Fact]
    public async Task Next_NeverClaimsAReceiptOfAnotherQueue_OrASignedOne()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var other = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 2");
        await FiscalTestData.SeedPendingReceiptAsync(_factory, other, 1);
        var signed = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE FiscalReceipts SET Status = 1, ReceiptIdentification = N'ft1#1' WHERE TransactionId = @t",
            ("@t", signed.TransactionId));
        var pending = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);

        Assert.Equal(pending.OperationId, await NextOperation(register.QueueId));
    }

    [Fact]
    public async Task Next_StampsTheClaim()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);

        var outcome = await Next(register.QueueId);

        Assert.Equal(_factory.Time.GetUtcNow(), (await Load(receipt.TransactionId)).Request.HandedOutAt);
        Assert.Equal(_factory.Time.GetUtcNow(), outcome.ClaimedAt);
    }

    [Fact]
    public async Task Next_WithinTheLease_ClaimsNothing_AndAfterTheLeaseTheSameRequestAgain_AndStaysOnItUntilItIsCompleted()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);
        var claimedAt = _factory.Time.GetUtcNow();

        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));

        // A second claim within the 30 s lease gets 0 rows: nothing is claimed, and the receipt behind the head is not claimed either.
        _factory.Time.Advance(TimeSpan.FromSeconds(10));
        var held = await Next(register.QueueId);
        Assert.Null(held.Document);
        Assert.Equal(FiscalNextWait.Held, held.Wait);
        Assert.Equal(claimedAt, (await Load(first.TransactionId)).Request.HandedOutAt);

        // The lease ran out (the holder died or hangs): the same request is claimed again, never the one behind it.
        _factory.Time.Advance(TimeSpan.FromSeconds(21));
        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));
        Assert.Equal(_factory.Time.GetUtcNow(), (await Load(first.TransactionId)).Request.HandedOutAt);
        _factory.Time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));
    }

    [Fact]
    public async Task Next_FollowsTheCompletionsInOrder_AndEndsEmpty()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipts = new List<FiscalTestData.PendingReceipt>();
        foreach (var number in new[] { 1, 2, 3 })
        {
            receipts.Add(await FiscalTestData.SeedPendingReceiptAsync(_factory, register, number));
        }

        foreach (var receipt in receipts)
        {
            Assert.Equal(receipt.OperationId, await NextOperation(register.QueueId));
            Assert.Equal(FiscalResultOutcome.Stored, await Post(receipt.OperationId, Answered(Signed($"ft{receipt.Number}#{receipt.Number}"))));
        }

        Assert.Null(await NextOperation(register.QueueId));
    }

    [Fact]
    public async Task Next_FromManyWorkersAtOnce_GivesTheClaimToExactlyOne_AndChangesNothingElse()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Next(register.QueueId))));

        var claimed = Assert.Single(outcomes, outcome => outcome.Document is not null);
        Assert.Equal(first.OperationId, claimed.Document!.OperationId);
        Assert.All(outcomes.Where(outcome => outcome.Document is null), outcome => Assert.Equal(FiscalNextWait.Held, outcome.Wait));
        Assert.Equal(2, (await LoadState(register.RegisterId)).PendingCount);
        var (receipt, request) = await Load(first.TransactionId);
        Assert.Equal(FiscalReceiptStatus.Pending, receipt.Status);
        Assert.Null(request.CompletedAt);
    }

    [Fact]
    public async Task Next_AfterTheCloudRefusedARequest_Pauses5Minutes_InsteadOfLoopingBetweenTheWorkerAndTheCloud()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);
        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));
        Assert.Equal(FiscalResultOutcome.Stored, await Post(first.OperationId, Answered("""{"title":"conflict"}""", 409)));

        // The worker asks again at once: nothing is claimed, and the receipt behind the stuck one is not claimed either.
        var paused = await Next(register.QueueId);
        Assert.Null(paused.Document);
        Assert.Equal(FiscalNextWait.Paused, paused.Wait);
        _factory.Time.Advance(TimeSpan.FromMinutes(4));
        Assert.Null(await NextOperation(register.QueueId));
        _factory.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));
    }

    [Fact]
    public async Task Next_AfterNoAnswer_ClaimsTheSameRequestAtOnce_WhenTheClaimWasReleased()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var claimed = await Next(register.QueueId);
        Assert.Equal(first.OperationId, claimed.Document!.OperationId);
        await Post(first.OperationId, Unreachable());

        // Not released: the lease holds the request for 30 s.
        Assert.Null(await NextOperation(register.QueueId));

        await Release(first.OperationId, claimed.ClaimedAt!.Value);

        Assert.Null((await Load(first.TransactionId)).Request.HandedOutAt);
        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));
    }

    [Fact]
    public async Task Release_OfALeaseThatWasClaimedAgain_ChangesNothing()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var firstClaim = await Next(register.QueueId);
        _factory.Time.Advance(TimeSpan.FromSeconds(31));
        var secondClaim = await Next(register.QueueId);
        Assert.NotNull(secondClaim.Document);

        await Release(first.OperationId, firstClaim.ClaimedAt!.Value);

        Assert.Equal(secondClaim.ClaimedAt, (await Load(first.TransactionId)).Request.HandedOutAt);
    }

    // ------------------------------------------------------------------ result: success

    [Fact]
    public async Task Result_201_CompletesTheReceipt_AndTheRequest_AndTheFiscalState()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var other = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);
        var start = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1, kind: 5);
        var body = Signed();

        var response = await Post(start.OperationId, Answered(body, 201));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        var (receipt, request) = await Load(start.TransactionId);
        Assert.Equal(FiscalReceiptStatus.Signed, receipt.Status);
        Assert.Equal("ft1#1", receipt.ReceiptIdentification);
        Assert.Equal("fiskaltrust2", receipt.CashBoxIdentification);
        // Recorded sandbox start receipt (S1): no QR item, only the text item "Decision 32".
        Assert.Null(receipt.QrData);
        Assert.Null(receipt.SignatureCaption);
        using (var texts = JsonDocument.Parse(receipt.TextSignatures!))
        {
            var text = Assert.Single(texts.RootElement.EnumerateArray());
            Assert.Equal("Decision 32", text.GetProperty("caption").GetString());
        }

        Assert.Equal(4707422694881099784, receipt.State);
        Assert.Equal(_factory.Time.GetUtcNow(), receipt.SignedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T22:23:27.2906064Z"), receipt.ResponseMoment);
        Assert.Equal((short?)201, request.HttpStatus);
        AssertSame(body, request.ResponseBody);
        Assert.Equal(_factory.Time.GetUtcNow(), request.CompletedAt);

        var state = await LoadState(register.RegisterId);
        Assert.Equal(1, state.PendingCount);
        Assert.Equal(4707422694881099784, state.LastState);
        Assert.Null(state.CertificateSerial); // the recorded sandbox start receipt has no QR item, so no serial (S1)
        Assert.Equal(RegisterFiscalStatus.InOperation, state.Status);
        Assert.Equal(FiscalReceiptStatus.Pending, (await Load(other.TransactionId)).Receipt.Status);
    }

    [Fact]
    public async Task Result_OfANullReceipt_DoesNotTouchTheCertificateSerial()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1, kind: 6);

        await Post(receipt.OperationId, Answered(Signed()));

        Assert.Null((await LoadState(register.RegisterId)).CertificateSerial);
        Assert.Equal(FiscalReceiptStatus.Signed, (await Load(receipt.TransactionId)).Receipt.Status);
    }

    [Fact]
    public async Task Result_200_IsTheReplayOfAnEarlierRequest_AndCompletesToo()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);

        var response = await Post(receipt.OperationId, Answered(Signed(), 200));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Equal(FiscalReceiptStatus.Signed, stored.Status);
        Assert.Equal((short?)200, request.HttpStatus);
    }

    [Fact]
    public async Task Result_WithAFailedSignatureDevice_CompletesAsDeviceFailed()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);

        await Post(receipt.OperationId, Answered(Signed("ftE#14", "device-failed-sale.response.json")));

        var (stored, _) = await Load(receipt.TransactionId);
        Assert.Equal(FiscalReceiptStatus.DeviceFailed, stored.Status);
        Assert.Equal("Sicherheitseinrichtung ausgefallen", stored.SignatureCaption);
        Assert.Equal(0, (await LoadState(register.RegisterId)).PendingCount);
    }

    // ------------------------------------------------------------------ result: idempotence and conflicts

    [Fact]
    public async Task Result_PostedTwice_IsStoredOnce()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);
        var body = Signed();
        await Post(receipt.OperationId, Answered(body));
        var before = await Load(receipt.TransactionId);
        _factory.Time.Advance(TimeSpan.FromMinutes(1));

        var again = await Post(receipt.OperationId, Answered(body));
        var replay = await Post(receipt.OperationId, Answered(body, 200));

        Assert.Equal(FiscalResultOutcome.Stored, again);
        Assert.Equal(FiscalResultOutcome.Stored, replay);
        var after = await Load(receipt.TransactionId);
        Assert.Equal(before.Receipt.SignedAt, after.Receipt.SignedAt);
        Assert.Equal(before.Request.CompletedAt, after.Request.CompletedAt);
        Assert.Equal((short?)201, after.Request.HttpStatus);
        Assert.Equal(1, (await LoadState(register.RegisterId)).PendingCount);
    }

    [Fact]
    public async Task Result_PostedAgainWithAnotherBody_Is409_AndChangesNothing()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var body = Signed("ft1#1");
        await Post(receipt.OperationId, Answered(body));

        foreach (var different in new FiscalResultInput[] { Answered(Signed("ft2#2")), Answered("""{"title":"conflict"}""", 409), Unreachable() })
        {
            var response = await Post(receipt.OperationId, different);
            Assert.Equal(FiscalResultOutcome.Conflict, response);
        }

        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Equal("ft1#1", stored.ReceiptIdentification);
        AssertSame(body, request.ResponseBody);
        Assert.Equal((short?)201, request.HttpStatus);
    }

    [Fact]
    public async Task Result_PostedByManyWorkersAtOnce_CompletesOnce_AndEveryoneIsAnswered()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 3);
        var body = Signed();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Post(receipt.OperationId, Answered(body, 201)))));

        Assert.All(responses, response => Assert.Equal(FiscalResultOutcome.Stored, response));
        Assert.Equal(2, (await LoadState(register.RegisterId)).PendingCount);
        Assert.Equal(FiscalReceiptStatus.Signed, (await Load(receipt.TransactionId)).Receipt.Status);
    }

    [Fact]
    public async Task Result_WithTwoDifferentBodiesAtOnce_StoresExactlyOne_AndRefusesTheOther()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var bodies = new[] { Signed("ft1#1"), Signed("ft2#2") };

        var responses = await Task.WhenAll(bodies.Select(body => Task.Run(() => Post(receipt.OperationId, Answered(body)))));

        Assert.Single(responses, r => r == FiscalResultOutcome.Stored);
        Assert.Single(responses, r => r == FiscalResultOutcome.Conflict);
        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Contains(stored.ReceiptIdentification, new[] { "ft1#1", "ft2#2" });
        Assert.Equal(stored.ReceiptIdentification, JsonNode.Parse(request.ResponseBody!)!["ftReceiptIdentification"]!.GetValue<string>());
        Assert.Equal(0, (await LoadState(register.RegisterId)).PendingCount);
    }

    [Fact]
    public async Task Result_ForManyReceiptsOfOneRegisterAtOnce_LosesNoUpdateOfThePendingCount()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipts = new List<FiscalTestData.PendingReceipt>();
        for (var number = 1; number <= 12; number++)
        {
            receipts.Add(await FiscalTestData.SeedPendingReceiptAsync(_factory, register, number));
        }

        var responses = await Task.WhenAll(receipts.Select(r => Task.Run(() => Post(r.OperationId, Answered(Signed($"ft{r.Number}#{r.Number}"))))));

        Assert.All(responses, response => Assert.Equal(FiscalResultOutcome.Stored, response));
        Assert.Equal(0, (await LoadState(register.RegisterId)).PendingCount);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        Assert.Equal(12, await db.FiscalReceipts.CountAsync(r => r.RegisterId == register.RegisterId && r.Status == FiscalReceiptStatus.Signed));
    }

    [Fact]
    public async Task Result_ForAReceiptThatIsNoLongerPending_ChangesNothingOfTheReceiptOrTheCount()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        // Completed behind the request's back (the conditional update of another writer won).
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE FiscalReceipts SET Status = 2, ReceiptIdentification = N'ftOther#9' WHERE TransactionId = @t; UPDATE RegisterFiscalStates SET PendingCount = 0 WHERE RegisterId = @r",
            ("@t", receipt.TransactionId), ("@r", register.RegisterId));

        var response = await Post(receipt.OperationId, Answered(Signed("ft1#1")));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Equal(FiscalReceiptStatus.SignedLate, stored.Status);
        Assert.Equal("ftOther#9", stored.ReceiptIdentification);
        Assert.Null(stored.QrData);
        Assert.Equal(0, (await LoadState(register.RegisterId)).PendingCount);
        Assert.NotNull(request.CompletedAt);
    }

    // ------------------------------------------------------------------ result: no signature

    [Fact]
    public async Task Result_409OfTheMiddleware_LeavesTheReceiptPending_AndStoresTheAnswer()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        const string conflict = """{"title":"The operation id was used with another body."}""";

        var response = await Post(receipt.OperationId, Answered(conflict, 409));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Equal(FiscalReceiptStatus.Pending, stored.Status);
        Assert.Equal((short?)409, request.HttpStatus);
        Assert.Equal(conflict, request.ResponseBody);
        Assert.Null(request.CompletedAt);
        Assert.Equal(1, (await LoadState(register.RegisterId)).PendingCount);
        Assert.Contains(_logs.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error && e.Text.Contains("FiscalRequestRefused", StringComparison.Ordinal));

        // A later answer can still complete it (the middleware healed).
        _factory.Time.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(receipt.OperationId, await NextOperation(register.QueueId));
        await Post(receipt.OperationId, Answered(Signed()));
        Assert.Equal(FiscalReceiptStatus.Signed, (await Load(receipt.TransactionId)).Receipt.Status);
        Assert.Equal(0, (await LoadState(register.RegisterId)).PendingCount);
    }

    [Fact]
    public async Task Result_UnreachableMiddleware_LeavesTheReceiptPending()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);

        var response = await Post(receipt.OperationId, Unreachable("connectionRefused"));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Equal(FiscalReceiptStatus.Pending, stored.Status);
        Assert.Equal((short?)0, request.HttpStatus);
        Assert.Null(request.ResponseBody);
        Assert.Null(request.CompletedAt);
        Assert.Equal(1, (await LoadState(register.RegisterId)).PendingCount);
    }

    [Fact]
    public async Task Result_OtherStatusesOfTheMiddleware_AreNotASignature()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);

        var response = await Post(receipt.OperationId, Answered(Signed(), 500));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        Assert.Equal(FiscalReceiptStatus.Pending, (await Load(receipt.TransactionId)).Receipt.Status);
        Assert.Equal((short?)500, (await Load(receipt.TransactionId)).Request.HttpStatus);
    }

    [Theory]
    [InlineData("notJson")]
    [InlineData("errorState")]
    [InlineData("cashBoxMismatch")]
    [InlineData("tooLarge")]
    public async Task Result_WithAnInvalidResponse_LeavesTheReceiptPending(string scenario)
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE Registers SET CashBoxIdentification = N'fiskaltrust2' WHERE Id = @r",
            ("@r", register.RegisterId));
        var receipt = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var body = scenario switch
        {
            "notJson" => "<html>proxy error</html>",
            "errorState" => """{"ftState":4707422698889735918,"ftStateData":{"Message":"No receipt found"}}""",
            "cashBoxMismatch" => Signed(cashBox: "OTHER-KASSE"),
            _ => $$"""{"ftReceiptIdentification":"ft1#1","pad":"{{new string('x', 70 * 1024)}}"}""",
        };

        var response = await Post(receipt.OperationId, Answered(body, 201));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        var (stored, request) = await Load(receipt.TransactionId);
        Assert.Equal(FiscalReceiptStatus.Pending, stored.Status);
        Assert.Null(stored.ReceiptIdentification);
        Assert.Null(request.CompletedAt);
        Assert.Equal((short?)201, request.HttpStatus);
        Assert.Equal(1, (await LoadState(register.RegisterId)).PendingCount);
        Assert.Contains(_logs.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error && e.Text.Contains("FiscalResponseRefused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Result_OutOfOrder_IsStoredBecauseTheMiddlewareHasSignedIt_AndLoggedAsAnError()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1);
        var second = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);

        var response = await Post(second.OperationId, Answered(Signed("ft2#2")));

        Assert.Equal(FiscalResultOutcome.Stored, response);
        Assert.Equal(FiscalReceiptStatus.Signed, (await Load(second.TransactionId)).Receipt.Status);
        Assert.Contains(_logs.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error && e.Text.Contains("FiscalResultOutOfOrder", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ result: request rules and logs

    [Fact]
    public async Task Result_ForAnUnknownOperation_Is404()
    {
        var response = await Post(Guid.NewGuid(), Unreachable());

        Assert.Equal(FiscalResultOutcome.NotFound, response);
    }

    [Fact]
    public async Task Logs_NeverContainABodyOrASecret()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        var first = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 1, body: """{"ftQueueID":"SECRET-REQUEST-MARKER"}""");
        var second = await FiscalTestData.SeedPendingReceiptAsync(_factory, register, 2);
        Assert.Equal(first.OperationId, await NextOperation(register.QueueId));
        await Post(first.OperationId, Answered("""{"detail":"SECRET-RESPONSE-MARKER"}""", 409));
        await Post(first.OperationId, Answered(Signed("SECRET-IDENT-MARKER")));
        await Post(second.OperationId, Answered("""{"note":"SECRET-RESPONSE-MARKER"}"""));

        foreach (var entry in _logs.Entries)
        {
            Assert.DoesNotContain("SECRET-", entry.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(entry.Values.Values, value => value.Contains("SECRET-", StringComparison.Ordinal));
        }

        Assert.Contains(_logs.Entries, e => e.Text.Contains("FiscalNext", StringComparison.Ordinal));
        Assert.Contains(_logs.Entries, e => e.Text.Contains("FiscalResult", StringComparison.Ordinal));
    }
}
