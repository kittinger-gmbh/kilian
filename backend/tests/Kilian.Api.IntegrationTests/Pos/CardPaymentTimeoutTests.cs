using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The 60 s timeout and unclear outcomes (feature 013, US2, T049; research R10, spec FR-027): after the deadline KILIAN terminates and waits up
/// to 20 s for SumUp's final status; without it the payment is <c>unclear</c>, checked every 30 s; an Admin may resolve it after 5 minutes,
/// SumUp is asked once more first. Success wins from every active status.
/// </summary>
public sealed class CardPaymentTimeoutTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentTimeoutTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
    }

    private int GetCheckoutCalls() => _api.Fake.Calls.Count(c => c.Operation == SumUpOperation.GetCheckout);

    [Fact]
    public async Task NoOutcomeFor60Seconds_MovesToTimingOut_AndTerminates_ThenCancelledEndsTimedOut()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        _api.Advance(TimeSpan.FromSeconds(57));
        var (before, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("running", before.GetProperty("status").GetString());
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));

        _api.Advance(TimeSpan.FromSeconds(3));
        var (timingOut, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("timingOut", timingOut.GetProperty("status").GetString());
        Assert.True(timingOut.GetProperty("active").GetBoolean());
        Assert.Equal(1, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));

        // The fake cancelled the checkout on terminate: the next lookup ends it.
        _api.Advance(TimeSpan.FromSeconds(2));
        var (ended, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("timedOut", ended.GetProperty("status").GetString());
        Assert.Equal("timedOut", ended.GetProperty("failureCode").GetString());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal(1, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));

        using var next = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 12.00m));
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
    }

    [Fact]
    public async Task ACustomerStillInPinAt60Seconds_WhoCompletesAt70_Succeeds()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        Assert.True(_api.Fake.MarkProcessing(setup.ReaderId));
        _api.Advance(TimeSpan.FromSeconds(60));
        var (timingOut, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("timingOut", timingOut.GetProperty("status").GetString());

        _api.Advance(TimeSpan.FromSeconds(10));
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        var (done, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", done.GetProperty("status").GetString());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 1, 47.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task APaymentThatStaysPending_IsUnclearAfter20SecondsMore_WithoutASale_AndBlocksTheRegister()
    {
        var setup = await _api.SeedAsync();
        var (paymentId, _, _) = await _api.MakeUnclearAsync(setup);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("unclear", json.GetProperty("status").GetString());
        Assert.True(json.GetProperty("active").GetBoolean());
        Assert.False(json.GetProperty("resolvable").GetBoolean());
        Assert.Equal(paymentId, json.GetProperty("id").GetGuid());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        using var blocked = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));
        await AssertRefusedAsync(blocked, "cardPaymentRunning");
    }

    [Fact]
    public async Task SumUpUnreachableForTheWholeWindow_AlsoEndsUnclear()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        _api.Advance(TimeSpan.FromSeconds(60));
        await _api.PollAsync(setup.RegisterId);
        _api.Fake.InjectFailure(SumUpOperation.GetCheckout, 503);
        _api.Advance(TimeSpan.FromSeconds(20));

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("unclear", json.GetProperty("status").GetString());
    }

    [Fact]
    public async Task TheSweeperChecksAnUnclearPaymentEvery30Seconds_AndSettlesItWhenSumUpIsSuccessful()
    {
        var setup = await _api.SeedAsync();
        await _api.MakeUnclearAsync(setup);
        var calls = GetCheckoutCalls();

        _api.Advance(TimeSpan.FromSeconds(10));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        _api.Advance(TimeSpan.FromSeconds(10));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        Assert.Equal(calls, GetCheckoutCalls());

        _api.Advance(TimeSpan.FromSeconds(10));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        Assert.Equal(calls + 1, GetCheckoutCalls());
        Assert.Equal((byte)4, await _api.StatusOf(setup.RegisterId));

        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        _api.Advance(TimeSpan.FromSeconds(29));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        Assert.Equal((byte)4, await _api.StatusOf(setup.RegisterId));
        _api.Advance(TimeSpan.FromSeconds(1));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal((byte)5, await _api.StatusOf(setup.RegisterId));
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task Resolve_BeforeFiveMinutes_IsNotUnclear_AndOfAPaymentThatIsNotUnclear_Too()
    {
        var setup = await _api.SeedAsync();
        var running = await _api.StartOkAsync(setup, 0.99m);
        var (_, runningETag) = await _api.PollAsync(setup.RegisterId);
        using var notYet = await _api.ResolveAsync(setup.RegisterId, running.GetProperty("id").GetGuid(), runningETag);
        await AssertRefusedAsync(notYet, "notUnclear");

        var other = await _api.SeedAsync();
        var (paymentId, _, unclearETag) = await _api.MakeUnclearAsync(other);
        _api.Advance(TimeSpan.FromMinutes(3));
        using var tooEarly = await _api.ResolveAsync(other.RegisterId, paymentId, unclearETag);
        await AssertRefusedAsync(tooEarly, "notUnclear");
        Assert.Equal((byte)4, await _api.StatusOf(other.RegisterId));
    }

    [Fact]
    public async Task Resolve_AfterFiveMinutes_WithSumUpStillPending_EndsResolvedFailed_AndStoresTheResolver()
    {
        var setup = await _api.SeedAsync();
        var (paymentId, _, unclearETag) = await _api.MakeUnclearAsync(setup);
        _api.Advance(TimeSpan.FromMinutes(5));
        var (resolvable, etag) = await _api.PollAsync(setup.RegisterId);
        Assert.True(resolvable.GetProperty("resolvable").GetBoolean());
        Assert.Equal(unclearETag, etag);

        using var response = await _api.ResolveAsync(setup.RegisterId, paymentId, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal("resolvedFailed", json.GetProperty("status").GetString());
        Assert.Equal("resolvedFailed", json.GetProperty("failureCode").GetString());
        Assert.False(json.GetProperty("active").GetBoolean());
        Assert.False(string.IsNullOrEmpty(await _api.Scalar<string>("SELECT ResolvedByName FROM CardPayments WHERE Id = @id", ("@id", paymentId))));
        Assert.NotNull(await _api.Scalar<object>("SELECT ResolvedAt FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.NotNull(await _api.Scalar<object>("SELECT ResolvedById FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));

        // The register and the terminal are free again (the reader is online and idle again).
        _api.Fake.UpdateReader(setup.ReaderId, "ONLINE", null, null);
        _api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Failed);
        using var next = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 12.00m));
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
    }

    [Fact]
    public async Task Resolve_AfterFiveMinutes_WithSumUpSuccessful_RecordsTheSale_AndReturnsSucceeded()
    {
        var setup = await _api.SeedAsync();
        var (paymentId, _, unclearETag) = await _api.MakeUnclearAsync(setup);
        _api.Advance(TimeSpan.FromMinutes(5));
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));

        using var response = await _api.ResolveAsync(setup.RegisterId, paymentId, unclearETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("succeeded", (await CardPaymentApi.ReadAsync(response)).GetProperty("status").GetString());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 1, 0.99m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Resolve_AsAUser_Is403()
    {
        var setup = await _api.SeedAsync();
        var (paymentId, _, unclearETag) = await _api.MakeUnclearAsync(setup);
        _api.Advance(TimeSpan.FromMinutes(5));

        using var response = await _api.ResolveAsync(setup.RegisterId, paymentId, unclearETag, Kilian.Api.IntegrationTests.Support.Caller.User);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal((byte)4, await _api.StatusOf(setup.RegisterId));
    }

    [Fact]
    public async Task Resolve_WithoutIfMatch_Is428_AndWithAStaleETag_Is412()
    {
        var setup = await _api.SeedAsync();
        var (paymentId, timingOutETag, _) = await _api.MakeUnclearAsync(setup);
        _api.Advance(TimeSpan.FromMinutes(5));

        using var missing = await _api.ResolveAsync(setup.RegisterId, paymentId, null);
        using var stale = await _api.ResolveAsync(setup.RegisterId, paymentId, timingOutETag);

        Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal((byte)4, await _api.StatusOf(setup.RegisterId));
    }

    [Fact]
    public async Task Resolve_OfAnotherRegistersPayment_Is404()
    {
        var setup = await _api.SeedAsync();
        var other = await _api.SeedAsync();
        var (paymentId, _, unclearETag) = await _api.MakeUnclearAsync(setup);
        _api.Advance(TimeSpan.FromMinutes(5));

        using var response = await _api.ResolveAsync(other.RegisterId, paymentId, unclearETag);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task WhileAPaymentIsUnclear_AStartOnAnotherRegisterOfTheSharedTerminal_IsTerminalBusy()
    {
        var first = await _api.SeedAsync();
        var second = await _api.SeedSharingAsync(first);
        await _api.MakeUnclearAsync(first);

        using var response = await _api.StartAsync(second.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), second.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "terminalBusy");
        Assert.Equal(0, await _api.PaymentRows(second.RegisterId));
    }
}
