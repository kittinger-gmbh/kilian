using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Races and crashes of the card refund on cancellation (feature 013, US6, T068; research R7): two parallel cancels of one card sale ask SumUp
/// once; a refund row left <c>pending</c> after a crash is resumed by a repeat of the cancellation id and by the sweeper, and the cancellation
/// is recorded exactly once.
/// </summary>
public sealed class CardCancelRaceTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardCancelRaceTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private async Task<(CardPaymentApi.Setup Setup, Guid SaleId)> SellAsync()
    {
        var setup = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 25.00m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        return (setup, saleId);
    }

    private async Task<HttpResponseMessage> CancelAsync(Guid registerId, Guid saleId, Guid cancellationId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"/api/pos/registers/{registerId}/transactions/{saleId}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = cancellationId.ToString() }));
    }

    private int Refunds => _api.Fake.Calls.Count(c => c.Operation == SumUpOperation.Refund);

    /// <summary>The crash: SumUp refunded, the refund row is <c>pending</c> with the cancellation id, nothing recorded.</summary>
    private async Task<Guid> CrashAfterRefundAsync(CardPaymentApi.Setup setup, Guid saleId)
    {
        var cancellation = Guid.CreateVersion7();
        var transactionId = await _api.Scalar<string>("SELECT SumUpTransactionId FROM CardPayments WHERE SaleId = @s", ("@s", saleId));
        Assert.True((await _api.Fake.RefundAsync(transactionId, CancellationToken.None)).IsSuccess);
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CardRefunds (Id, OriginalTransactionId, CancellationId, CardPaymentId, Amount, Status, RequestedAt, RequestedById, RequestedByName) " +
            "SELECT NEWID(), @s, @c, CardPaymentId, CardAmount, 1, @at, @by, 'Test' FROM RegisterTransactions WHERE Id = @s",
            ("@s", saleId), ("@c", cancellation), ("@at", _api.Clock.Now), ("@by", Guid.NewGuid()));
        _ = setup;
        return cancellation;
    }

    [Fact]
    public async Task ParallelDoubleCancel_AsksSumUpOnce_GivesOneCreated_AndOneAlreadyCancelled()
    {
        for (var run = 0; run < 20; run++)
        {
            var (setup, saleId) = await SellAsync();
            var before = Refunds;

            var responses = await Task.WhenAll(
                CancelAsync(setup.RegisterId, saleId, Guid.CreateVersion7()),
                CancelAsync(setup.RegisterId, saleId, Guid.CreateVersion7()));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("alreadyCancelled", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(refused)));
            Assert.Equal(before + 1, Refunds);
            Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE CancelsTransactionId = @s", ("@s", saleId)));
            Assert.Equal((0m, 2, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        }
    }

    [Fact]
    public async Task PendingRefundAfterACrash_IsResumedByARepeatOfTheSameId_AndRecordedOnce()
    {
        var (setup, saleId) = await SellAsync();
        var cancellation = await CrashAfterRefundAsync(setup, saleId);
        var before = Refunds;

        using var first = await CancelAsync(setup.RegisterId, saleId, cancellation);
        using var second = await CancelAsync(setup.RegisterId, saleId, cancellation);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains(_api.Fake.Calls, call => call.Operation == SumUpOperation.FindTransaction && call.ReaderId is null);
        Assert.Equal(before, Refunds);
        Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE CancelsTransactionId = @s", ("@s", saleId)));
        Assert.Equal((byte)2, await _api.Scalar<byte>("SELECT Status FROM CardRefunds WHERE OriginalTransactionId = @s", ("@s", saleId)));
        Assert.Equal((0m, 2, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task APendingRefund_WithAnotherCancellationId_IsRefused_AsAlreadyCancelled()
    {
        var (setup, saleId) = await SellAsync();
        await CrashAfterRefundAsync(setup, saleId);

        using var response = await CancelAsync(setup.RegisterId, saleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("alreadyCancelled", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
    }

    [Fact]
    public async Task TheSweeper_ResumesAPendingRefundOlderThan30Seconds()
    {
        var (setup, saleId) = await SellAsync();
        await CrashAfterRefundAsync(setup, saleId);

        // Younger than 30 s: a request may still be working on it.
        _api.Advance(TimeSpan.FromSeconds(20));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));

        _api.Advance(TimeSpan.FromSeconds(11));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal(2, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal((byte)2, await _api.Scalar<byte>("SELECT Status FROM CardRefunds WHERE OriginalTransactionId = @s", ("@s", saleId)));
        Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE CancelsTransactionId = @s", ("@s", saleId)));
        Assert.Equal((0m, 2, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));

        // A second step finds nothing to do.
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
    }
}
