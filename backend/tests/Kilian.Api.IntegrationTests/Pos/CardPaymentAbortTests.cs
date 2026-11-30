using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// "Zahlung abbrechen" (feature 013, US2, T048; research R9, R10, spec FR-027): <c>DELETE /api/pos/registers/{id}/card-payment</c> asks the
/// terminal to terminate and keeps the payment <c>running</c> until SumUp confirms; a device that is processing cannot be aborted; success
/// always wins, also after an abort request; the call needs the <c>If-Match</c> of the payment (428 missing, 412 stale).
/// </summary>
public sealed class CardPaymentAbortTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentAbortTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
    }

    [Fact]
    public async Task AbortWhileRunning_Returns202_ThenTheNextRefreshEndsItAborted_AndANewStartIsAllowedAtOnce()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_CARD", null);
        var (_, etag) = await _api.PollAsync(setup.RegisterId);

        using var response = await _api.AbortAsync(setup.RegisterId, etag);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.True(json.GetProperty("abortRequested").GetBoolean());
        Assert.Equal("running", json.GetProperty("status").GetString());
        Assert.Equal(1, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));
        Assert.NotNull(response.Headers.ETag);
        Assert.NotEqual(etag, response.Headers.ETag!.ToString());

        _api.Advance(TimeSpan.FromSeconds(2));
        var (after, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("aborted", after.GetProperty("status").GetString());
        Assert.Equal("aborted", after.GetProperty("failureCode").GetString());
        Assert.False(after.GetProperty("active").GetBoolean());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));

        using var next = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 12.00m));
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
    }

    [Fact]
    public async Task AbortWhileTheDeviceIsProcessing_IsAbortNotPossible_AndThePaymentKeepsRunning_ThenSucceeds()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        Assert.True(_api.Fake.MarkProcessing(setup.ReaderId));
        var (_, etag) = await _api.PollAsync(setup.RegisterId);

        using var response = await _api.AbortAsync(setup.RegisterId, etag);

        await AssertRefusedAsync(response, "abortNotPossible");
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));
        var (still, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("running", still.GetProperty("status").GetString());
        Assert.False(still.GetProperty("abortRequested").GetBoolean());

        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        _api.Advance(TimeSpan.FromSeconds(2));
        var (done, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", done.GetProperty("status").GetString());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task SuccessWinsAfterAnAbortRequest_AndTheSaleIsRecordedOnce()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_PIN", null);
        var (_, etag) = await _api.PollAsync(setup.RegisterId);

        // The customer finishes just before the terminate request arrives: the terminal keeps the payment.
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        using var response = await _api.AbortAsync(setup.RegisterId, etag);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        _api.Advance(TimeSpan.FromSeconds(2));
        var (after, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", after.GetProperty("status").GetString());
        Assert.True(after.GetProperty("abortRequested").GetBoolean());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 1, 47.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task AbortWithoutAnActivePayment_IsNoCardPayment()
    {
        var setup = await _api.SeedAsync();

        using var none = await _api.AbortAsync(setup.RegisterId, "W/\"0000000000000000\"");
        await AssertRefusedAsync(none, "noCardPayment");

        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(TimeSpan.FromSeconds(2));
        await _api.PollAsync(setup.RegisterId);
        var (_, etag) = await _api.PollAsync(setup.RegisterId);
        using var ended = await _api.AbortAsync(setup.RegisterId, etag);
        await AssertRefusedAsync(ended, "noCardPayment");
    }

    [Fact]
    public async Task AbortOfAnUnknownRegister_Is404()
    {
        using var response = await _api.AbortAsync(Guid.NewGuid(), "W/\"0000000000000000\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AbortAndSuccessRacingOnTwoThreads_EndWithExactlyOneFinalStatus_AndSucceededWheneverSumUpIsSuccessful_TwentyTimes()
    {
        for (var run = 0; run < 20; run++)
        {
            var setup = await _api.SeedAsync();
            await _api.StartOkAsync(setup, 47.00m);
            _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_PIN", null);
            var (_, etag) = await _api.PollAsync(setup.RegisterId);
            Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
            _api.Advance(TimeSpan.FromSeconds(2));

            var responses = await Task.WhenAll(_api.AbortAsync(setup.RegisterId, etag), _api.GetAsync(setup.RegisterId));
            Assert.Contains(responses[0].StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.Conflict, HttpStatusCode.PreconditionFailed });
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NoContent });
            foreach (var response in responses)
            {
                response.Dispose();
            }

            _api.Advance(TimeSpan.FromSeconds(2));
            var (final, _) = await _api.PollAsync(setup.RegisterId);

            Assert.Equal("succeeded", final.GetProperty("status").GetString());
            Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
            Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM CardPayments WHERE RegisterId = @r AND [Status] = 5", ("@r", setup.RegisterId)));
        }
    }

    [Fact]
    public async Task AbortAndCancellationRacingOnTwoThreads_EndAborted_WithoutASale_TwentyTimes()
    {
        for (var run = 0; run < 20; run++)
        {
            var setup = await _api.SeedAsync();
            await _api.StartOkAsync(setup, 47.00m);
            _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_CARD", null);
            var (_, etag) = await _api.PollAsync(setup.RegisterId);

            using var abort = await _api.AbortAsync(setup.RegisterId, etag);
            Assert.Equal(HttpStatusCode.Accepted, abort.StatusCode);
            _api.Advance(TimeSpan.FromSeconds(2));
            var polls = await Task.WhenAll(_api.GetAsync(setup.RegisterId), _api.GetAsync(setup.RegisterId), _api.GetAsync(setup.RegisterId));
            foreach (var poll in polls)
            {
                poll.Dispose();
            }

            Assert.Equal((byte)7, await _api.StatusOf(setup.RegisterId));
            Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        }
    }

    [Fact]
    public async Task AbortWithoutIfMatch_Is428_AndTheTerminalIsNotAsked()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);

        using var response = await _api.AbortAsync(setup.RegisterId, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));
    }

    [Fact]
    public async Task AbortWithAStaleETag_Is412_AndNoTerminateCallIsMade()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        var (_, staleETag) = await _api.PollAsync(setup.RegisterId);
        _api.Advance(TimeSpan.FromSeconds(60));
        var (timingOut, freshETag) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("timingOut", timingOut.GetProperty("status").GetString());
        Assert.NotEqual(staleETag, freshETag);
        var terminates = _api.CallCount(setup.ReaderId, SumUpOperation.Terminate);

        using var response = await _api.AbortAsync(setup.RegisterId, staleETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(terminates, _api.CallCount(setup.ReaderId, SumUpOperation.Terminate));
        var (still, _) = await _api.PollAsync(setup.RegisterId);
        Assert.False(still.GetProperty("abortRequested").GetBoolean());
    }

    [Fact]
    public async Task TwoPollsWithoutAStatusChange_ReturnTheSameETag_EvenWhenTheProgressChanged()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        var (first, firstETag) = await _api.PollAsync(setup.RegisterId);
        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_PIN", null);
        _api.Advance(TimeSpan.FromSeconds(3));

        var (second, secondETag) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("running", first.GetProperty("status").GetString());
        Assert.Equal("waitingForPin", second.GetProperty("progress").GetString());
        Assert.Equal(firstETag, secondETag);
    }
}
