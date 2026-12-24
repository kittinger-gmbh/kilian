using System.Net;
using System.Text.Json;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Following and settling a card payment (feature 013, US1, T036; research R4, R5, R9): <c>GET /api/pos/registers/{id}/card-payment</c> asks
/// SumUp at most once per 2 s, shows the progress, and on success records the sale with its card part exactly once, on the day the payment
/// started, without refusing it for a changed article (FR-025); a failed payment records nothing; a total that differs from the requested
/// amount is never settled (FR-029). The fake clock drives SumUp's 2 s.
/// </summary>
public sealed class CardPaymentSettleTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentSettleTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private async Task<JsonElement> StartAndSucceedAsync(CardPaymentApi.Setup setup, decimal price)
    {
        await _api.StartOkAsync(setup, price);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        return (await _api.PollAsync(setup.RegisterId)).Body;
    }

    [Fact]
    public async Task BeforeCompletion_ShowsRunning_WithTheProgressOfTheReader()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_CARD", null);

        var (first, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("running", first.GetProperty("status").GetString());
        Assert.Equal("waitingForCard", first.GetProperty("progress").GetString());

        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_PIN", null);
        _api.Advance(TimeSpan.FromSeconds(2));
        var (second, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("running", second.GetProperty("status").GetString());
        Assert.Equal("waitingForPin", second.GetProperty("progress").GetString());
    }

    [Fact]
    public async Task Success_RecordsTheSaleWithItsCardPart_AndLeavesTheBalance()
    {
        var setup = await _api.SeedAsync();

        var json = await StartAndSucceedAsync(setup, 47.00m);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.False(json.GetProperty("active").GetBoolean());
        var sale = json.GetProperty("sale");
        Assert.Equal(1, sale.GetProperty("number").GetInt32());
        Assert.Equal("sale", sale.GetProperty("kind").GetString());
        Assert.Equal("card", sale.GetProperty("paymentMethod").GetString());
        Assert.Equal(47.00m, sale.GetProperty("cardAmount").GetDecimal());
        Assert.Equal(0m, sale.GetProperty("amount").GetDecimal());
        Assert.Equal(0m, sale.GetProperty("balanceAfter").GetDecimal());
        Assert.Equal(47.00m, sale.GetProperty("total").GetDecimal());
        Assert.Equal(47.00m, sale.GetProperty("turnoverAfter").GetDecimal());
        Assert.Equal(JsonValueKind.Null, sale.GetProperty("given").ValueKind);
        var tax = Assert.Single(sale.GetProperty("taxTotals").EnumerateArray());
        Assert.Equal(20m, tax.GetProperty("taxRate").GetDecimal());
        Assert.Equal(47.00m, tax.GetProperty("gross").GetDecimal());
        var card = sale.GetProperty("card");
        Assert.Equal(47.00m, card.GetProperty("amount").GetDecimal());
        Assert.False(string.IsNullOrEmpty(card.GetProperty("terminalName").GetString()));
        Assert.StartsWith("FAKE", card.GetProperty("transactionCode").GetString());
        // Feature 012, T075: the brand and the last four digits SumUp reports (the fake reports VISA and 4242).
        Assert.Equal("VISA", card.GetProperty("cardType").GetString());
        Assert.Equal("4242", card.GetProperty("cardLast4").GetString());

        Assert.Equal((0m, 1, 47.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(-1m, await PosTestData.StockOfAsync(_factory, setup.ArticleId, setup.LocationId));
        var paymentId = json.GetProperty("id").GetGuid();
        Assert.Equal(paymentId, await _api.Scalar<Guid>("SELECT CardPaymentId FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.StartsWith("txn_fake_", await _api.Scalar<string>("SELECT SumUpTransactionId FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.StartsWith("FAKE", await _api.Scalar<string>("SELECT TransactionCode FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.Equal("VISA", await _api.Scalar<string>("SELECT CardType FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.Equal("4242", await _api.Scalar<string>("SELECT CardLast4 FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.Equal(1, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
    }

    [Fact]
    public async Task SplitPayment_BooksTheCashPartIntoTheBalance_AndTheCardPartIntoTheTransaction()
    {
        var setup = await _api.SeedAsync();
        using var started = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 20.00m, cashPart: 5.00m, given: 10.00m));
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        var sale = json.GetProperty("sale");
        Assert.Equal("cashAndCard", sale.GetProperty("paymentMethod").GetString());
        Assert.Equal(5.00m, sale.GetProperty("amount").GetDecimal());
        Assert.Equal(15.00m, sale.GetProperty("cardAmount").GetDecimal());
        Assert.Equal(10.00m, sale.GetProperty("given").GetDecimal());
        Assert.Equal(5.00m, sale.GetProperty("change").GetDecimal());
        Assert.Equal((5.00m, 1, 20.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task SumUpIsAskedAtMostOncePerTwoSeconds_PerPayment()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);

        for (var i = 0; i < 5; i++)
        {
            await _api.PollAsync(setup.RegisterId);
            _api.Advance(TimeSpan.FromMilliseconds(300));
        }

        Assert.Equal(1, _api.CallCount(setup.ReaderId, SumUpOperation.GetCheckout));
        _api.Advance(TimeSpan.FromSeconds(2));
        await _api.PollAsync(setup.RegisterId);
        Assert.Equal(2, _api.CallCount(setup.ReaderId, SumUpOperation.GetCheckout));
    }

    [Fact]
    public async Task Declined_EndsFailed_WithDeclined_AndRecordsNothing()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 11.00m);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("failed", json.GetProperty("status").GetString());
        Assert.Equal("declined", json.GetProperty("failureCode").GetString());
        Assert.False(json.GetProperty("active").GetBoolean());
        Assert.Equal(setup.ArticleId, json.GetProperty("sale").GetProperty("lines")[0].GetProperty("articleId").GetGuid());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));

        // The register is free again at once.
        using var again = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task FailedOnTheDevice_EndsFailed()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 5.00m);
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Failed));

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("failed", json.GetProperty("status").GetString());
        Assert.Equal("declined", json.GetProperty("failureCode").GetString());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task Settling_IsIdempotent_TwoPollsAfterSuccess_RecordOneSale()
    {
        var setup = await _api.SeedAsync();
        var first = await StartAndSucceedAsync(setup, 47.00m);

        var (second, _) = await _api.PollAsync(setup.RegisterId);
        _api.Advance(TimeSpan.FromSeconds(3));
        var (third, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", second.GetProperty("status").GetString());
        Assert.Equal("succeeded", third.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("sale").GetProperty("id").GetGuid(), third.GetProperty("sale").GetProperty("id").GetGuid());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 1, 47.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task ArticleDeactivatedDuringThePayment_IsStillRecorded_AndTheLogNamesTheReason()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        await PosTestData.SetArticleActiveAsync(_factory, setup.ArticleId, false);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        var line = Assert.Single(_api.Logs, l => l.Text.Contains("recorded after a card payment", StringComparison.Ordinal));
        Assert.Equal("articleInactive", line.Values["Reason"]);
        Assert.Equal(LogLevel.Warning, line.Level);
    }

    [Fact]
    public async Task SuccessAfterMidnight_WhileTheStartDayIsStillOpen_IsRecordedOnTheStartDay()
    {
        var setup = await _api.SeedAsync();
        _api.Advance(TimeSpan.FromHours(13) + TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(7)); // 23:56 in Vienna
        var startDate = PosTestData.Today(_factory);
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, await PosTestData.SeedDayAsync(_factory, setup.RegisterId, startDate));
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(TimeSpan.FromMinutes(10));
        Assert.NotEqual(startDate, PosTestData.Today(_factory));

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(startDate.ToString("yyyy-MM-dd"), json.GetProperty("sale").GetProperty("businessDay").GetString());
        var paymentDay = await _api.Scalar<Guid>("SELECT DayId FROM CardPayments WHERE RegisterId = @r", ("@r", setup.RegisterId));
        Assert.Equal(paymentDay, await _api.Scalar<Guid>("SELECT DayId FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task NothingActiveOrRecent_Returns204()
    {
        var setup = await _api.SeedAsync();

        using var none = await _api.GetAsync(setup.RegisterId);
        Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);

        await StartAndSucceedAsync(setup, 47.00m);
        _api.Advance(TimeSpan.FromMinutes(9));
        using var recent = await _api.GetAsync(setup.RegisterId);
        Assert.Equal(HttpStatusCode.OK, recent.StatusCode);

        _api.Advance(TimeSpan.FromMinutes(2));
        using var old = await _api.GetAsync(setup.RegisterId);
        Assert.Equal(HttpStatusCode.NoContent, old.StatusCode);
    }

    [Fact]
    public async Task AnotherRegisterWithoutPayment_Returns204_AndAnUnknownRegister404()
    {
        var first = await _api.SeedAsync();
        var second = await _api.SeedAsync();
        await _api.StartOkAsync(first, 47.00m);

        using var other = await _api.GetAsync(second.RegisterId);
        using var unknown = await _api.GetAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NoContent, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Get_Anonymous_Returns401()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.GetAsync(setup.RegisterId, Caller.Anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ETag_ChangesWithTheStatus_NotWithTheProgress()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_CARD", null);
        var (_, first) = await _api.PollAsync(setup.RegisterId);
        _api.Fake.UpdateReader(setup.ReaderId, null, "WAITING_FOR_PIN", null);
        _api.Advance(TimeSpan.FromSeconds(2));
        var (body, second) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("waitingForPin", body.GetProperty("progress").GetString());
        Assert.StartsWith("W/\"", first);
        Assert.Equal(first, second);

        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Failed));
        _api.Advance(TimeSpan.FromSeconds(2));
        var (_, third) = await _api.PollAsync(setup.RegisterId);
        Assert.NotEqual(first, third);
    }

    [Fact]
    public async Task AmountReportedBySumUpDiffers_MovesToUnclear_LogsAWarning_AndRecordsNoSale()
    {
        var setup = await _api.SeedAsync();
        var started = await _api.StartOkAsync(setup, 47.00m);
        Assert.True(_api.Fake.OverrideReportedAmount(setup.ReaderId, 4800));
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("unclear", json.GetProperty("status").GetString());
        Assert.True(json.GetProperty("active").GetBoolean());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        var line = Assert.Single(_api.Logs, l => l.Text.StartsWith("CardPaymentAmountMismatch", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(started.GetProperty("id").GetGuid().ToString(), line.Values["CardPaymentId"]);
        Assert.Equal(47m, decimal.Parse(line.Values["Expected"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(48m, decimal.Parse(line.Values["Reported"], System.Globalization.CultureInfo.InvariantCulture));

        // A later poll does not settle it nor log again.
        _api.Advance(TimeSpan.FromSeconds(3));
        var (again, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("unclear", again.GetProperty("status").GetString());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        Assert.Single(_api.Logs, l => l.Text.StartsWith("CardPaymentAmountMismatch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SumUpUnreachable_DuringAPoll_LeavesThePaymentRunning()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        _api.Fake.InjectFailure(SumUpOperation.GetCheckout, 503);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (down, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("running", down.GetProperty("status").GetString());

        _api.Fake.ClearFailures();
        _api.Advance(TimeSpan.FromSeconds(2));
        var (up, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", up.GetProperty("status").GetString());
    }
}
