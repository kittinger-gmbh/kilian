using System.Net;
using System.Net.Http.Json;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.CardTerminals;

/// <summary>One factory with the test-auth switch (the fake SumUp client) for a whole test class.</summary>
public sealed class CardTerminalFixture : IDisposable
{
    public KilianFactory Factory { get; } = CardTerminalApi.NewFactory();

    public void Dispose() => Factory.Dispose();
}

/// <summary>
/// The fake SumUp client (contracts/sumup.md#test-double, T020): the amount rules of the checkouts on the fake clock, <c>READER_BUSY</c>,
/// terminate, the refund rule (13,00 is not refundable), the failure codes of a reader, and the test endpoints that drive the fake, which
/// exist only with test auth.
/// </summary>
public sealed class FakeSumUpClientTests : IClassFixture<CardTerminalFixture>
{
    private readonly CardTerminalApi _api;
    private readonly ISumUpClient _sumUp;

    public FakeSumUpClientTests(CardTerminalFixture fixture)
    {
        _api = new CardTerminalApi(fixture.Factory);
        // Starting the host applies the migrations (the factory creates the database).
        _ = fixture.Factory.CreateClient();
        _sumUp = fixture.Factory.Services.GetRequiredService<ISumUpClient>();
    }

    private static CheckoutRequest Request(long cents) => new(cents, "KILIAN Test", Guid.NewGuid().ToString());

    /// <summary>A paired, online reader of the fake, unique per test.</summary>
    private string NewReader()
    {
        var readerId = "rdr_unit_" + Guid.NewGuid().ToString("N");
        _api.Fake.AddReader(readerId, "Solo Test");
        return readerId;
    }

    private async Task<SumUpCheckout> Start(string readerId, long cents)
    {
        var result = await _sumUp.CreateCheckoutAsync(readerId, Request(cents), CancellationToken.None);
        Assert.True(result.IsSuccess, result.Failure?.Code);
        return result.Value!;
    }

    private async Task<SumUpCheckoutStatus> StatusOf(string readerId, string checkoutId) =>
        (await _sumUp.GetCheckoutAsync(readerId, checkoutId, CancellationToken.None)).Value!.Status;

    private async Task<string?> CheckoutFailure(string readerId, long cents) =>
        (await _sumUp.CreateCheckoutAsync(readerId, Request(cents), CancellationToken.None)).Failure?.Code;

    private async Task<SumUpTransaction> SuccessfulTransaction(string clientTransactionId)
    {
        var found = await _sumUp.FindTransactionAsync(clientTransactionId, CancellationToken.None);
        return found.Value ?? throw new InvalidOperationException("The checkout has no transaction.");
    }

    [Fact]
    public void WithTestAuth_TheFakeIsTheSumUpClient() => Assert.IsType<FakeSumUpClient>(_sumUp);

    [Fact]
    public async Task PairingCodes_TestCodesPair_OtherCodesAreInvalid()
    {
        var paired = await _sumUp.PairReaderAsync("TEST0001", "Solo Theke", CancellationToken.None);
        var twice = await _sumUp.PairReaderAsync("TEST0001", "Solo Theke", CancellationToken.None);
        var other = await _sumUp.PairReaderAsync("SOLO1234", "Solo Theke", CancellationToken.None);

        Assert.True(paired.IsSuccess);
        Assert.Equal("virtual-solo", paired.Value!.DeviceModel);
        Assert.Equal("pairingCodeInvalid", twice.Failure?.Code);
        Assert.Equal("pairingCodeInvalid", other.Failure?.Code);
    }

    [Fact]
    public async Task WholeEuros_AreSuccessfulTwoSecondsLaterOnTheFakeClock_AndTheCallIsRecorded()
    {
        var reader = NewReader();
        var checkout = await Start(reader, 2500);

        Assert.Equal(SumUpCheckoutStatus.Pending, await StatusOf(reader, checkout.CheckoutId));
        _api.Advance(TimeSpan.FromSeconds(1.9));
        Assert.Equal(SumUpCheckoutStatus.Pending, await StatusOf(reader, checkout.CheckoutId));
        _api.Advance(TimeSpan.FromSeconds(0.1));
        Assert.Equal(SumUpCheckoutStatus.Successful, await StatusOf(reader, checkout.CheckoutId));
        Assert.Contains(_api.Fake.Calls, call => call.Operation == SumUpOperation.CreateCheckout && call.ReaderId == reader && call.Cents == 2500);
    }

    [Fact]
    public async Task ElevenEuro_AndFortyTwoEuro55_Fail()
    {
        var reader = NewReader();

        var eleven = await Start(reader, 1100);
        Assert.Equal(SumUpCheckoutStatus.Failed, await StatusOf(reader, eleven.CheckoutId));
        var fortyTwo = await Start(reader, 4255);
        Assert.Equal(SumUpCheckoutStatus.Failed, await StatusOf(reader, fortyTwo.CheckoutId));
    }

    [Fact]
    public async Task NinetyNineCents_StaysPending()
    {
        var reader = NewReader();
        var checkout = await Start(reader, 99);

        _api.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(SumUpCheckoutStatus.Pending, await StatusOf(reader, checkout.CheckoutId));
    }

    [Fact]
    public async Task ReaderBusy_WhileACheckoutIsPending_AndFreeAfterTerminate()
    {
        var reader = NewReader();
        await Start(reader, 99);

        Assert.Equal("terminalBusy", await CheckoutFailure(reader, 500));

        var terminated = await _sumUp.TerminateAsync(reader, CancellationToken.None);
        Assert.True(terminated.IsSuccess);
        var next = await Start(reader, 500);
        Assert.Equal(SumUpCheckoutStatus.Successful, await StatusOfAfterTwoSeconds(reader, next.CheckoutId));
    }

    [Fact]
    public async Task Terminate_CancelsAPendingCheckout_ButNotAProcessingOne()
    {
        var reader = NewReader();
        var pending = await Start(reader, 99);
        await _sumUp.TerminateAsync(reader, CancellationToken.None);
        Assert.Equal(SumUpCheckoutStatus.Cancelled, await StatusOf(reader, pending.CheckoutId));

        var processing = await Start(reader, 99);
        Assert.True(_api.Fake.MarkProcessing(reader));
        _api.Advance(TimeSpan.FromSeconds(5));
        await _sumUp.TerminateAsync(reader, CancellationToken.None);
        Assert.Equal(SumUpCheckoutStatus.Pending, await StatusOf(reader, processing.CheckoutId));

        Assert.True(_api.Fake.CompleteCheckout(reader, SumUpCheckoutStatus.Successful));
        Assert.Equal(SumUpCheckoutStatus.Successful, await StatusOf(reader, processing.CheckoutId));
    }

    [Fact]
    public async Task SuccessfulTransaction_ReportsTheCardBrandAndTheLastFourDigits()
    {
        var reader = NewReader();
        var checkout = await Start(reader, 2500);
        _api.Advance(TimeSpan.FromSeconds(2));

        var transaction = await SuccessfulTransaction(checkout.ClientTransactionId!);

        Assert.Equal("VISA", transaction.CardType);
        Assert.Equal("4242", transaction.CardLast4);
    }

    [Fact]
    public async Task Refunds_SucceedOnce_ExceptForAThirteenEuroSale()
    {
        var reader = NewReader();
        var checkout = await Start(reader, 2500);
        _api.Advance(TimeSpan.FromSeconds(2));
        var transaction = await SuccessfulTransaction(checkout.ClientTransactionId!);

        Assert.True((await _sumUp.RefundAsync(transaction.Id, CancellationToken.None)).IsSuccess);
        Assert.Equal("notRefundable", (await _sumUp.RefundAsync(transaction.Id, CancellationToken.None)).Failure?.Code);
        Assert.Equal("REFUNDED", (await SuccessfulTransaction(checkout.ClientTransactionId!)).Status);

        var thirteen = await Start(reader, 1300);
        _api.Advance(TimeSpan.FromSeconds(2));
        var thirteenTransaction = await SuccessfulTransaction(thirteen.ClientTransactionId!);
        Assert.Equal("refundNotAllowed", (await _sumUp.RefundAsync(thirteenTransaction.Id, CancellationToken.None)).Failure?.Code);
    }

    [Fact]
    public async Task OfflineReader_RefusesCheckoutTerminateAndMenuLock()
    {
        var reader = NewReader();
        Assert.True(_api.Fake.UpdateReader(reader, "OFFLINE", null, null));

        Assert.Equal("terminalOffline", await CheckoutFailure(reader, 2500));
        Assert.Equal("terminalOffline", (await _sumUp.TerminateAsync(reader, CancellationToken.None)).Failure?.Code);
        Assert.Equal("terminalOffline", (await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).Failure?.Code);
    }

    [Fact]
    public async Task MenuLockSupport_IsTrueByDefault_AndFalseRefusesTheLockUntilItIsFlipped()
    {
        var reader = NewReader();
        Assert.True((await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).IsSuccess);

        Assert.True(_api.Fake.UpdateReader(reader, null, null, false));
        Assert.Equal("unsupportedFirmware", (await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).Failure?.Code);

        Assert.True(_api.Fake.UpdateReader(reader, null, null, true));
        Assert.True((await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).IsSuccess);
    }

    [Theory]
    [InlineData("READER_OFFLINE", "terminalOffline")]
    [InlineData("READER_ACTION_FAILED", "actionFailed")]
    public async Task FailNext_FailsExactlyTheNextMenuLock_ThenClears(string code, string expected)
    {
        var reader = NewReader();
        Assert.True(_api.Fake.UpdateReader(reader, null, null, null, code));

        Assert.Equal(expected, (await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).Failure?.Code);
        Assert.True((await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task FailNext_DoesNotAffectOtherOperations()
    {
        var reader = NewReader();
        Assert.True(_api.Fake.UpdateReader(reader, null, null, null, "READER_ACTION_FAILED"));

        Assert.True((await _sumUp.GetStatusAsync(reader, CancellationToken.None)).IsSuccess);
        Assert.Equal("actionFailed", (await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).Failure?.Code);
    }

    [Fact]
    public async Task PairingOptions_ApplyToTheNextPairedReader()
    {
        _api.Fake.SetPairingOptions("TEST0771", menuLockSupport: false, failNext: null);
        _api.Fake.SetPairingOptions("TEST0772", menuLockSupport: null, failNext: "READER_OFFLINE");

        var unsupported = (await _sumUp.PairReaderAsync("TEST0771", "Solo A", CancellationToken.None)).Value!;
        var failing = (await _sumUp.PairReaderAsync("TEST0772", "Solo B", CancellationToken.None)).Value!;
        var plain = (await _sumUp.PairReaderAsync("TEST0773", "Solo C", CancellationToken.None)).Value!;

        Assert.Equal("unsupportedFirmware", (await _sumUp.SetMenuLockAsync(unsupported.Id, "4826", CancellationToken.None)).Failure?.Code);
        Assert.Equal("terminalOffline", (await _sumUp.SetMenuLockAsync(failing.Id, "4826", CancellationToken.None)).Failure?.Code);
        Assert.True((await _sumUp.SetMenuLockAsync(failing.Id, "4826", CancellationToken.None)).IsSuccess);
        Assert.True((await _sumUp.SetMenuLockAsync(plain.Id, "4826", CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task TestEndpoints_SetMenuLockSupportAndFailNext_OnReadersAndPairingCodes()
    {
        var client = _api.Factory.CreateClient();
        var reader = NewReader();

        var off = await client.PutAsync($"/api/test/sumup/readers/{reader}", JsonContent.Create(new { menuLockSupport = false }));
        Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);
        Assert.Equal("unsupportedFirmware", (await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).Failure?.Code);

        var on = await client.PutAsync($"/api/test/sumup/readers/{reader}", JsonContent.Create(new { menuLockSupport = true, failNext = "READER_ACTION_FAILED" }));
        Assert.Equal(HttpStatusCode.NoContent, on.StatusCode);
        Assert.Equal("actionFailed", (await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).Failure?.Code);
        Assert.True((await _sumUp.SetMenuLockAsync(reader, "4826", CancellationToken.None)).IsSuccess);

        var invalid = await client.PutAsync($"/api/test/sumup/readers/{reader}", JsonContent.Create(new { failNext = "SOMETHING" }));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var pairing = await client.PutAsync("/api/test/sumup/pairing/TEST0781", JsonContent.Create(new { menuLockSupport = false }));
        Assert.Equal(HttpStatusCode.NoContent, pairing.StatusCode);
        var paired = (await _sumUp.PairReaderAsync("TEST0781", "Solo D", CancellationToken.None)).Value!;
        Assert.Equal("unsupportedFirmware", (await _sumUp.SetMenuLockAsync(paired.Id, "4826", CancellationToken.None)).Failure?.Code);

        var pairingFailing = await client.PutAsync("/api/test/sumup/pairing/TEST0782", JsonContent.Create(new { failNext = "READER_OFFLINE" }));
        Assert.Equal(HttpStatusCode.NoContent, pairingFailing.StatusCode);
        var failing = (await _sumUp.PairReaderAsync("TEST0782", "Solo E", CancellationToken.None)).Value!;
        Assert.Equal("terminalOffline", (await _sumUp.SetMenuLockAsync(failing.Id, "4826", CancellationToken.None)).Failure?.Code);
    }

    [Fact]
    public async Task UnknownReader_IsTerminalOfflineAndUnpaired()
    {
        var failure = (await _sumUp.GetStatusAsync("rdr_missing", CancellationToken.None)).Failure;

        Assert.Equal("terminalOffline", failure?.Code);
        Assert.True(failure!.Unpaired);
    }

    [Fact]
    public async Task TestEndpoints_DriveTheFakeOverHttp()
    {
        var client = _api.Factory.CreateClient();
        var reader = NewReader();

        var offline = await client.PutAsync($"/api/test/sumup/readers/{reader}", JsonContent.Create(new { status = "OFFLINE" }));
        Assert.Equal(HttpStatusCode.NoContent, offline.StatusCode);
        Assert.Equal("terminalOffline", await CheckoutFailure(reader, 2500));

        var online = await client.PutAsync($"/api/test/sumup/readers/{reader}", JsonContent.Create(new { status = "ONLINE" }));
        Assert.Equal(HttpStatusCode.NoContent, online.StatusCode);
        var checkout = await Start(reader, 99);

        var complete = await client.PostAsync($"/api/test/sumup/readers/{reader}/complete", null);
        Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        Assert.Equal(SumUpCheckoutStatus.Successful, await StatusOf(reader, checkout.CheckoutId));
        var noPending = await client.PostAsync($"/api/test/sumup/readers/{reader}/complete", null);
        Assert.Equal(HttpStatusCode.Conflict, noPending.StatusCode);

        var unknown = await client.PostAsync("/api/test/sumup/readers/rdr_missing/fail", null);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task TestEndpoints_AreNotMappedWithoutTestAuth()
    {
        // An Admin (authenticated) reaches the route table: an unmapped path is 404, not a test endpoint.
        using var plain = new KilianFactory();
        using var client = plain.CreateClientAs(Caller.Admin);

        var put = await client.PutAsync("/api/test/sumup/readers/rdr_any", JsonContent.Create(new { status = "OFFLINE" }));
        var complete = await client.PostAsync("/api/test/sumup/readers/rdr_any/complete", null);

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, complete.StatusCode);
    }

    private async Task<SumUpCheckoutStatus> StatusOfAfterTwoSeconds(string readerId, string checkoutId)
    {
        _api.Advance(TimeSpan.FromSeconds(2));
        return await StatusOf(readerId, checkoutId);
    }
}
