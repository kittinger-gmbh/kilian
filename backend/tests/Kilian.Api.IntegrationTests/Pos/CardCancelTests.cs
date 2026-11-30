using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Cancelling a sale with a card part (feature 013, US6, T067; research R7, contracts <c>cancelSale</c>): the full card part is refunded through
/// SumUp first, the cancellation is recorded with the negated card and cash part and the refund id, only the cash part is checked against the
/// balance, a refused refund records nothing and can be retried with a new id, and a repeat of the cancellation id never refunds twice.
/// </summary>
public sealed class CardCancelTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardCancelTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private sealed record CardSale(CardPaymentApi.Setup Setup, Guid SaleId);

    /// <summary>A sale paid by card (and <paramref name="cashPart"/> in cash), settled through the fake terminal.</summary>
    private async Task<CardSale> SellAsync(decimal price, decimal cashPart = 0m)
    {
        var setup = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, price, saleId, cashPart);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (json, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        return new CardSale(setup, saleId);
    }

    private async Task<HttpResponseMessage> CancelAsync(CardSale sold, Guid cancellationId, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync(
            $"/api/pos/registers/{sold.Setup.RegisterId}/transactions/{sold.SaleId}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = cancellationId.ToString() }));
    }

    private int Refunds => _api.Fake.Calls.Count(c => c.Operation == SumUpOperation.Refund);

    private Task<string> RefundStatuses(Guid saleId) =>
        _api.Scalar<string>("SELECT CONCAT(Status, ':', ISNULL(FailureCode, '')) FROM CardRefunds WHERE OriginalTransactionId = @s", ("@s", saleId));

    [Fact]
    public async Task CardSale_IsRefundedInFull_AndRecordedWithTheNegatedCardPart()
    {
        var sold = await SellAsync(25.00m);
        var cancellation = Guid.CreateVersion7();

        using var response = await CancelAsync(sold, cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal("cancellation", json.GetProperty("kind").GetString());
        Assert.Equal(0m, json.GetProperty("amount").GetDecimal());
        Assert.Equal(-25.00m, json.GetProperty("cardAmount").GetDecimal());
        Assert.Equal(-25.00m, json.GetProperty("total").GetDecimal());
        Assert.Equal("card", json.GetProperty("paymentMethod").GetString());
        Assert.Equal(0m, json.GetProperty("balanceAfter").GetDecimal());
        Assert.Equal(1, Refunds);
        Assert.Equal("2:", await RefundStatuses(sold.SaleId));
        Assert.Equal(
            await _api.Scalar<Guid>("SELECT Id FROM CardRefunds WHERE OriginalTransactionId = @s", ("@s", sold.SaleId)),
            await _api.Scalar<Guid>("SELECT CardRefundId FROM RegisterTransactions WHERE Id = @c", ("@c", cancellation)));
        Assert.Equal((0m, 2, 0m), await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal(0m, await PosTestData.StockOfAsync(_factory, sold.Setup.ArticleId, sold.Setup.LocationId));
        Assert.Contains(_api.Logs, log => log.Text.StartsWith("CardRefund ", StringComparison.Ordinal) && log.Text.Contains("succeeded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SplitSale_RefundsTheCardPart_AndPaysTheCashPartOutOfTheBalance()
    {
        var sold = await SellAsync(20.00m, cashPart: 5.00m);
        Assert.Equal((5.00m, 1, 20.00m), await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));

        using var response = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal(-5.00m, json.GetProperty("amount").GetDecimal());
        Assert.Equal(-15.00m, json.GetProperty("cardAmount").GetDecimal());
        Assert.Equal("cashAndCard", json.GetProperty("paymentMethod").GetString());
        Assert.Equal(1, Refunds);
        Assert.Equal((0m, 2, 0m), await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));
    }

    [Fact]
    public async Task SplitSale_ChecksOnlyTheCashPartAgainstTheBalance_BeforeRefunding()
    {
        var sold = await SellAsync(20.00m, cashPart: 5.00m);
        await PosTestData.SetBalanceAsync(_factory, sold.Setup.RegisterId, 4.99m);

        using var response = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("insufficientCash", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(0, Refunds);
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM CardRefunds"));

        await PosTestData.SetBalanceAsync(_factory, sold.Setup.RegisterId, 5.00m);
        using var retry = await CancelAsync(sold, Guid.CreateVersion7());
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    [Fact]
    public async Task RefundNotAllowed_IsRefused_RecordsNothing_AndAllowsARetryWithANewId()
    {
        var sold = await SellAsync(13.00m);
        var before = await PosTestData.StateAsync(_factory, sold.Setup.RegisterId);

        using var response = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal("cardRefundFailed", CardPaymentApi.Code(json));
        Assert.Equal("refundNotAllowed", json.GetProperty("detail").GetProperty("code").GetString());
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal(before, await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal("3:refundNotAllowed", await RefundStatuses(sold.SaleId));
        Assert.Equal(-1m, await PosTestData.StockOfAsync(_factory, sold.Setup.ArticleId, sold.Setup.LocationId));

        // A retry with a new id reuses the failed row and asks SumUp again.
        using var retry = await CancelAsync(sold, Guid.CreateVersion7());
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal("refundNotAllowed", (await CardPaymentApi.ReadAsync(retry)).GetProperty("detail").GetProperty("code").GetString());
        Assert.Equal(2, Refunds);
        Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM CardRefunds"));
    }

    [Fact]
    public async Task ARetryAfterAFailure_UsesANewCancellationId_AndSucceeds()
    {
        var sold = await SellAsync(25.00m);
        _api.Fake.InjectFailure(SumUpOperation.Refund, 503);

        using var failed = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        var json = await CardPaymentApi.ReadAsync(failed);
        Assert.Equal("cardRefundFailed", CardPaymentApi.Code(json));
        Assert.Equal("serviceUnavailable", json.GetProperty("detail").GetProperty("code").GetString());
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal("3:serviceUnavailable", await RefundStatuses(sold.SaleId));

        _api.Fake.ClearFailures();
        var cancellation = Guid.CreateVersion7();
        using var retry = await CancelAsync(sold, cancellation);

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal("2:", await RefundStatuses(sold.SaleId));
        Assert.Equal(cancellation, await _api.Scalar<Guid>("SELECT CancellationId FROM CardRefunds WHERE OriginalTransactionId = @s", ("@s", sold.SaleId)));
    }

    [Fact]
    public async Task NotRefundableAtSumUp_ButRefundedThere_CountsAsSucceeded_AndIsRecorded()
    {
        var sold = await SellAsync(25.00m);

        // The refund went through at SumUp earlier (for example a lost answer): the fake now answers 409 and the lookup says REFUNDED.
        var transactionId = await _api.Scalar<string>("SELECT SumUpTransactionId FROM CardPayments WHERE SaleId = @s", ("@s", sold.SaleId));
        Assert.True((await _api.Fake.RefundAsync(transactionId, CancellationToken.None)).IsSuccess);
        var callsBefore = Refunds;

        using var response = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(callsBefore + 1, Refunds);
        Assert.Contains(_api.Fake.Calls, call => call.Operation == SumUpOperation.FindTransaction);
        Assert.Equal("2:", await RefundStatuses(sold.SaleId));
        Assert.Equal(-25.00m, (await CardPaymentApi.ReadAsync(response)).GetProperty("cardAmount").GetDecimal());
    }

    [Fact]
    public async Task NotRefundableAtSumUp_AndNotRefunded_IsRefused_WithNotRefundable()
    {
        var sold = await SellAsync(25.00m);
        _api.Fake.InjectFailure(SumUpOperation.Refund, 409);

        using var response = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notRefundable", (await CardPaymentApi.ReadAsync(response)).GetProperty("detail").GetProperty("code").GetString());
        Assert.Equal("3:notRefundable", await RefundStatuses(sold.SaleId));
    }

    [Fact]
    public async Task RepeatWithTheSameId_AfterSuccess_AnswersTheStoredCancellation_WithoutAnotherRefund()
    {
        var sold = await SellAsync(25.00m);
        var cancellation = Guid.CreateVersion7();
        using var first = await CancelAsync(sold, cancellation);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var repeat = await CancelAsync(sold, cancellation);

        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(cancellation, (await CardPaymentApi.ReadAsync(repeat)).GetProperty("id").GetGuid());
        Assert.Equal(1, Refunds);
        Assert.Equal(2, await PosTestData.CountTransactionsAsync(_factory, sold.Setup.RegisterId));
    }

    [Fact]
    public async Task SaleOfAClosedDay_IsCancelledOnTodaysDay()
    {
        var sold = await SellAsync(25.00m);
        var originalDay = (await PosTestData.TransactionAsync(_factory, sold.SaleId)).DayId;
        var yesterday = PosTestData.Today(_factory).AddDays(-1).ToDateTime(TimeOnly.MinValue);
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterDays SET Date = @d, Status = 2 WHERE Id = @id", ("@d", yesterday), ("@id", originalDay));
        await PosTestData.SetOpenDayAsync(_factory, sold.Setup.RegisterId, null);

        using var response = await CancelAsync(sold, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(PosTestData.Today(_factory).ToString("yyyy-MM-dd"), (await CardPaymentApi.ReadAsync(response)).GetProperty("businessDay").GetString());
        Assert.Equal((byte)2, await _api.Scalar<byte>("SELECT Status FROM RegisterDays WHERE Id = @id", ("@id", originalDay)));
    }

    [Fact]
    public async Task SaleWithoutAStoredSumUpTransaction_IsRefused_WithNotRefundable_AndNothingChanges()
    {
        var setup = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 25.00m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        await PosTestData.ExecuteAsync(_factory, "UPDATE CardPayments SET SumUpTransactionId = NULL WHERE SaleId = @s", ("@s", saleId));

        using var response = await CancelAsync(new CardSale(setup, saleId), Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notRefundable", (await CardPaymentApi.ReadAsync(response)).GetProperty("detail").GetProperty("code").GetString());
        Assert.Equal(0, Refunds);
    }
}
