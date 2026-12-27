using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.History;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Connecting a register to its fiskaltrust queue (feature 012, T048, T056, T124; research R8, R26): <c>PUT /api/registers/{id}/fiscal/queue</c>
/// checks the queue directly on the cloud cashbox (echo, then the status journal of the queue, at most 10 s) and stores queue id and Kassen-ID
/// only on success. No middleware installation takes part. The cloud is <see cref="FakeFiscalCloud"/>; its calls are read from <c>Cloud.Calls</c>.
/// </summary>
public sealed class QueueConnectionTests : IDisposable
{
    private const string CashBox = FakeFiscalCloud.CashBoxIdentification;
    private const string StatusJournalType = "4707422694881103872";

    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly FiscalApi _api;

    public QueueConnectionTests() => _api = new FiscalApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task<string> ETagOf(HttpClient client, Guid registerId)
    {
        using var response = await client.GetAsync($"/api/registers/{registerId:D}");
        return response.Headers.ETag!.Tag;
    }

    private static Task<HttpResponseMessage> Connect(HttpClient client, Guid registerId, string? ifMatch, object? body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/registers/{registerId:D}/fiscal/queue")
        {
            Content = new StringContent(JsonSerializer.Serialize(body ?? new { }), Encoding.UTF8, "application/json"),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> Connect(HttpClient client, Guid registerId, Guid queueId) =>
        await Connect(client, registerId, await ETagOf(client, registerId), new { queueId });

    private static async Task AssertRefused(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await ReadJson(response)).GetProperty("code").GetString());
    }

    private Task<(Guid? Queue, string? CashBox, int FiscalRows)> RegisterRow(Guid registerId) => RegisterRowOf(_factory, registerId);

    private static string JournalAnswer(Guid queue, string cashBox = CashBox) =>
        $$"""{"QueueATList":[{"ftQueueATId":"{{queue:D}}","CashBoxIdentification":"{{cashBox}}"}],"SignaturCreationUnitATList":[]}""";

    // ------------------------------------------------------------------ success

    [Fact]
    public async Task Success_StoresTheQueueAndTheKassenId_AndAnswersTheFiscalOverview()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        var queue = Guid.NewGuid();
        using var client = Admin();
        var etagBefore = await ETagOf(client, registerId);

        using var response = await Connect(client, registerId, etagBefore, new { queueId = queue });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etagBefore, response.Headers.ETag!.Tag);
        Assert.Equal(response.Headers.ETag!.Tag, await ETagOf(client, registerId));
        var body = await ReadJson(response);
        Assert.Equal("connected", body.GetProperty("status").GetString());
        Assert.Equal(queue, body.GetProperty("queueId").GetGuid());
        Assert.Equal(CashBox, body.GetProperty("cashBoxIdentification").GetString());
        Assert.Equal(0, body.GetProperty("pendingCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("startReceipt").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("receiptPrinter").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("steps").GetProperty("fonRegistered").ValueKind);

        Assert.Equal((queue, CashBox, 1), await RegisterRow(registerId));
        Assert.Equal(
            1,
            await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM RegisterFiscalStates WHERE RegisterId = @r AND Status = 1 AND PendingCount = 0", ("@r", registerId)));

        // The check asked the cloud for an echo and the status journal of this queue, in this order, and nothing else.
        var calls = _api.Cloud.Calls;
        Assert.Equal(["echo", "journal"], calls.Select(call => call.Path));
        Assert.Contains(queue.ToString("D"), calls[1].Body, StringComparison.Ordinal);
        Assert.Contains(StatusJournalType, calls[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Success_NeedsNoMiddlewareInstallation()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["echo", "journal"], _api.Cloud.Calls.Select(call => call.Path));
    }

    [Fact]
    public async Task Success_IsRecordedInTheRegistersHistory()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        var queue = Guid.NewGuid();
        using var client = Admin();

        (await Connect(client, registerId, queue)).Dispose();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var entry = await db.HistoryEntries.AsNoTracking().SingleAsync(e => e.EntityType == HistoryEntityType.Register && e.EntityId == registerId);
        Assert.Equal(HistoryEvent.Changed, entry.Event);
        using var changes = JsonDocument.Parse(entry.Changes);
        var fields = changes.RootElement.EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!, c => c.GetProperty("new").GetString());
        Assert.Equal(queue.ToString("D"), fields["fiscalQueue"]);
        Assert.Equal(CashBox, fields["cashBoxIdentification"]);
    }

    [Fact]
    public async Task ConnectingTheSameQueueAgain_ChecksAgainAndChangesNothing()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        var queue = Guid.NewGuid();
        using var client = Admin();
        (await Connect(client, registerId, queue)).Dispose();
        var etag = await ETagOf(client, registerId);

        using var again = await Connect(client, registerId, queue);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(etag, again.Headers.ETag!.Tag);
        Assert.Equal(4, _api.Cloud.Calls.Count);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        Assert.Equal(1, await db.HistoryEntries.CountAsync(e => e.EntityType == HistoryEntityType.Register && e.EntityId == registerId));
    }

    [Fact]
    public async Task AnotherQueue_ReplacesTheFirstWhileNoStartReceiptExists()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        using var client = Admin();
        (await Connect(client, registerId, Guid.NewGuid())).Dispose();
        var second = Guid.NewGuid();

        using var response = await Connect(client, registerId, second);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(second, (await RegisterRow(registerId)).Queue);
    }

    // ------------------------------------------------------------------ the cloud

    [Fact]
    public async Task WhenSigningIsNotConfigured_IsFiscalNotConfigured_AndNothingIsSent()
    {
        using var factory = FiscalApi.NewE2EFactory(autoPrint: false, extra: new Dictionary<string, string?> { ["Fiscal:Enabled"] = "false" });
        var registerId = await FiscalTestData.SeedRegisterAsync(factory, "Kasse 1");
        using var client = factory.CreateClientAs(Caller.Admin);

        using var response = await Connect(client, registerId, Guid.NewGuid());

        await AssertRefused(response, "fiscalNotConfigured");
        Assert.Empty(factory.Services.GetRequiredService<FakeFiscalCloud>().Calls);
        Assert.Equal((null, null, 0), await RegisterRowOf(factory, registerId));
    }

    [Fact]
    public async Task RejectedCredentials_AreFiscalCredentialsRejected_AndStoreNothing()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        _api.Cloud.Mode = FakeFiscalCloudMode.CredentialsRejected;
        using var client = Admin();
        var etag = await ETagOf(client, registerId);

        using var response = await Connect(client, registerId, etag, new { queueId = Guid.NewGuid() });

        await AssertRefused(response, "fiscalCredentialsRejected");
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
        Assert.Equal(etag, await ETagOf(client, registerId));
    }

    [Theory]
    [InlineData(FakeFiscalCloudMode.Unreachable)]
    [InlineData(FakeFiscalCloudMode.RateLimited)]
    public async Task AnUnreachableOrLimitedCloud_IsFiscalUnreachable_AndStoresNothing(FakeFiscalCloudMode mode)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        _api.Cloud.Mode = mode;
        using var client = Admin();
        var etag = await ETagOf(client, registerId);

        using var response = await Connect(client, registerId, etag, new { queueId = Guid.NewGuid() });

        await AssertRefused(response, "fiscalUnreachable");
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
        Assert.Equal(etag, await ETagOf(client, registerId));
    }

    [Fact]
    public async Task AnEchoThatFailsWithBadRequest_IsFiscalUnreachable()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        _api.Cloud.Override = call => call.Path == "echo" ? (HttpStatusCode.BadRequest, """{"title":"Bad Request"}""") : null;
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        await AssertRefused(response, "fiscalUnreachable");
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
    }

    public static TheoryData<string> UnknownQueueAnswers => new()
    {
        "journalRefused",
        "journalWithoutTheQueue",
        "journalNotJson",
        "journalWithoutKassenId",
        "kassenIdWithUnderscore",
    };

    [Theory]
    [MemberData(nameof(UnknownQueueAnswers))]
    public async Task AQueueTheCloudDoesNotKnow_IsQueueUnknown_AndStoresNothing(string scenario)
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        _api.Cloud.Override = call =>
        {
            if (call.Path != "journal")
            {
                return null;
            }

            var queue = Guid.Parse(call.Queue);
            return scenario switch
            {
                "journalRefused" => (HttpStatusCode.NotFound, """{"title":"not found"}"""),
                "journalWithoutTheQueue" => (HttpStatusCode.OK, JournalAnswer(Guid.NewGuid())),
                "journalNotJson" => (HttpStatusCode.OK, "<html>nope</html>"),
                "journalWithoutKassenId" => (HttpStatusCode.OK, $$"""{"QueueATList":[{"ftQueueATId":"{{queue:D}}","CashBoxIdentification":null}]}"""),
                _ => (HttpStatusCode.OK, JournalAnswer(queue, "KILIAN_1")),
            };
        };
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        await AssertRefused(response, "queueUnknown");
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
    }

    // ------------------------------------------------------------------ registers and queues

    [Fact]
    public async Task AQueueOfAnotherRegister_IsQueueInUse_WithTheRegistersName_BeforeAnyCloudCall()
    {
        var first = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse Eins");
        var second = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse Zwei");
        var queue = Guid.NewGuid();
        using var client = Admin();
        (await Connect(client, first, queue)).Dispose();
        var callsBefore = _api.Cloud.Calls.Count;

        using var response = await Connect(client, second, queue);

        await AssertRefused(response, "queueInUse");
        Assert.Equal("Kasse Eins", (await ReadJson(response)).GetProperty("details").GetProperty("register").GetString());
        Assert.Equal(callsBefore, _api.Cloud.Calls.Count);
        Assert.Equal((null, null, 0), await RegisterRow(second));
    }

    [Fact]
    public async Task TwoRegistersConnectingTheSameQueueAtOnce_OnlyOneWins()
    {
        var first = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse Eins");
        var second = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse Zwei");
        var queue = Guid.NewGuid();
        using var client = Admin();
        var etagFirst = await ETagOf(client, first);
        var etagSecond = await ETagOf(client, second);

        var results = await Task.WhenAll(
            Connect(client, first, etagFirst, new { queueId = queue }),
            Connect(client, second, etagSecond, new { queueId = queue }));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var refused = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("queueInUse", (await ReadJson(refused)).GetProperty("code").GetString());
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM Registers WHERE FiscalQueueId = @q", ("@q", queue)));
        foreach (var result in results)
        {
            result.Dispose();
        }
    }

    [Fact]
    public async Task AfterTheStartReceipt_IsStartReceiptExists_ForANewAndTheSameQueue()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, "Kasse 1");
        await FiscalTestData.InsertTransactionAsync(_factory, register.RegisterId, 1, kind: 5, dayId: null, amount: 0m);
        using var client = Admin();

        using var another = await Connect(client, register.RegisterId, Guid.NewGuid());
        using var same = await Connect(client, register.RegisterId, register.QueueId);

        await AssertRefused(another, "startReceiptExists");
        await AssertRefused(same, "startReceiptExists");
        Assert.Empty(_api.Cloud.Calls);
        Assert.Equal(register.QueueId, (await RegisterRow(register.RegisterId)).Queue);
    }

    [Fact]
    public async Task WhileACardPaymentRuns_IsCardPaymentRunning()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        await FiscalTestData.InsertCardPaymentAsync(_factory, registerId, status: 2);
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        await AssertRefused(response, "cardPaymentRunning");
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
        Assert.Empty(_api.Cloud.Calls);
    }

    [Fact]
    public async Task ACardPaymentThatSucceeded_DoesNotBlockTheConnection()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        await FiscalTestData.InsertCardPaymentAsync(_factory, registerId, status: 5);
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ACardPaymentStartedDuringTheCheck_IsCardPaymentRunning()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        _api.Cloud.BeforeAnswer = (call, _) => call.Path == "journal"
            ? FiscalTestData.InsertCardPaymentAsync(_factory, registerId, status: 2)
            : Task.CompletedTask;
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        await AssertRefused(response, "cardPaymentRunning");
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
    }

    [Fact]
    public async Task ARegisterChangedDuringTheCheck_IsPreconditionFailed_AndStoresNothing()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        _api.Cloud.BeforeAnswer = (call, _) => call.Path == "journal"
            ? PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET Name = N'Kasse umbenannt' WHERE Id = @r", ("@r", registerId))
            : Task.CompletedTask;
        using var client = Admin();

        using var response = await Connect(client, registerId, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal((null, null, 0), await RegisterRow(registerId));
    }

    // ------------------------------------------------------------------ request rules

    [Fact]
    public async Task Preconditions_AndValidation()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        using var client = Admin();
        var etag = await ETagOf(client, registerId);
        var queue = Guid.NewGuid();

        using (var unknown = await Connect(client, Guid.NewGuid(), etag, new { queueId = queue }))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        using (var missing = await Connect(client, registerId, null, new { queueId = queue }))
        {
            Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);
        }

        using (var stale = await Connect(client, registerId, "\"AAAAAAAAAAA=\"", new { queueId = queue }))
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        }

        foreach (var (body, code) in new (object, string)[]
        {
            (new { }, "required"),
            (new { queueId = "not-a-guid" }, "required"),
            (new { queueId = Guid.Empty }, "invalidValue"),
        })
        {
            using var response = await Connect(client, registerId, etag, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal([code], (await ReadJson(response)).GetProperty("errors").GetProperty("queueId").EnumerateArray().Select(e => e.GetString()!));
        }

        Assert.Empty(_api.Cloud.Calls);
    }

    [Fact]
    public async Task OnlyAdminsMayConnectAQueue()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, "Kasse 1");
        foreach (var (caller, expected) in new[] { (Caller.User, HttpStatusCode.Forbidden), (Caller.NoRole, HttpStatusCode.Forbidden), (Caller.Anonymous, HttpStatusCode.Unauthorized) })
        {
            using var client = _factory.CreateClientAs(caller);
            using var response = await Connect(client, registerId, "\"AAAAAAAAAAA=\"", new { queueId = Guid.NewGuid() });
            Assert.Equal(expected, response.StatusCode);
        }

        Assert.Empty(_api.Cloud.Calls);
    }

    private static async Task<(Guid? Queue, string? CashBox, int FiscalRows)> RegisterRowOf(KilianFactory factory, Guid registerId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var register = await db.Registers.AsNoTracking().SingleAsync(r => r.Id == registerId);
        var rows = await db.RegisterFiscalStates.AsNoTracking().CountAsync(s => s.RegisterId == registerId);
        return (register.FiscalQueueId, register.CashBoxIdentification, rows);
    }
}
