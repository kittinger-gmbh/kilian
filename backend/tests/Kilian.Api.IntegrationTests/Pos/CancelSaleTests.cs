using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using Kilian.Api.Pos;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Cancelling a finalized sale (Storno; FR-030a to FR-030e, research R4/R8, contract <c>cancelSale</c>): a cancellation is a new transaction
/// on today's business day with the next number and the link to the sale; its lines and tax totals are the original's negated; the
/// balance and the turnover fall by the negated total; stock goes back through a sale movement with the reason "Storno" at the original
/// location; a sale can be cancelled once; deactivated articles do not block; the original's day may be closed. Quickstart scenario 8 is
/// the numbers test.
/// </summary>
public sealed class CancelSaleTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CancelSaleTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    /// <summary>A sold basket: 2 × A (20 %, 4,50 € with 1,00 € line discount) and 1 × B (10 %, 10,00 €), 10 % transaction discount, total 16,20 €.</summary>
    private sealed record Sold(SaleApi.PosSetup Setup, Guid Article, Guid Book, Guid SaleId, int SaleNumber);

    private static string CancelUrl(Guid registerId, Guid transactionId) => $"/api/pos/registers/{registerId}/transactions/{transactionId}/cancel";

    private static JsonObject CancelBody(Guid id) => new() { ["id"] = id.ToString() };

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid registerId, Guid transactionId, Guid cancellationId) =>
        client.PostAsync(CancelUrl(registerId, transactionId), SaleApi.Content(CancelBody(cancellationId)));

    private static decimal Money(JsonElement element, string property) => element.GetProperty(property).GetDecimal();

    private async Task<Sold> SellBasketAsync(Caller caller = Caller.User)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Stumpenkerze"));
        var book = await SaleApi.SeedArticleAsync(_factory, 10m, SaleApi.UniqueName("Kochbuch"));
        await PosTestData.SeedStockAsync(_factory, article, setup.LocationId, 5m);
        await PosTestData.SeedStockAsync(_factory, book, setup.LocationId, 5m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(caller);
        var sale = SaleApi.Sale(id, SaleApi.Line(article, 2m, 4.50m, lineDiscount: 1.00m), SaleApi.Line(book, 1m, 10.00m));
        sale["discount"] = new JsonObject { ["kind"] = "percent", ["value"] = 10 };
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var number = (await ArticleApi.ReadJson(response)).GetProperty("number").GetInt32();
        return new Sold(setup, article, book, id, number);
    }

    private static string Today(KilianFactory factory) => PosTestData.Today(factory).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Cancel_Returns201_WithTheNextNumber_AndLinksBothWays()
    {
        var sold = await SellBasketAsync();
        var cancellation = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal("cancellation", json.GetProperty("kind").GetString());
        Assert.Equal(sold.SaleNumber + 1, json.GetProperty("number").GetInt32());
        Assert.Equal(sold.SaleId, json.GetProperty("cancels").GetProperty("id").GetGuid());
        Assert.Equal(sold.SaleNumber, json.GetProperty("cancels").GetProperty("number").GetInt32());
        Assert.Equal(Today(_factory), json.GetProperty("businessDay").GetString());

        var original = await client.GetAsync(SaleApi.TransactionUrl(sold.Setup.RegisterId, sold.SaleId));
        var originalJson = await ArticleApi.ReadJson(original);
        Assert.Equal(cancellation, originalJson.GetProperty("cancelledBy").GetProperty("id").GetGuid());
        Assert.Equal(sold.SaleNumber + 1, originalJson.GetProperty("cancelledBy").GetProperty("number").GetInt32());

        var row = await PosTestData.TransactionAsync(_factory, cancellation);
        Assert.Equal((byte)2, row.Kind);
        Assert.Equal(sold.SaleId, row.CancelsTransactionId);
    }

    [Fact]
    public async Task Cancel_NegatesTheLines_OfTheOriginal()
    {
        var sold = await SellBasketAsync();
        var cancellation = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var originals = await PosTestData.SaleLinesAsync(_factory, sold.SaleId);
        var negated = await PosTestData.SaleLinesAsync(_factory, cancellation);
        Assert.Equal(originals.Count, negated.Count);
        for (var index = 0; index < originals.Count; index++)
        {
            var (original, cancel) = (originals[index], negated[index]);
            Assert.Equal(original.ArticleId, cancel.ArticleId);
            Assert.Equal(original.UnitPrice, cancel.UnitPrice);
            Assert.Equal(original.TaxRateId, cancel.TaxRateId);
            Assert.Equal(original.AccountId, cancel.AccountId);
            Assert.Equal(-original.Count, cancel.Count);
            Assert.Equal(original.LineDiscount, cancel.LineDiscount);
            Assert.Equal(-original.DistributedDiscount, cancel.DistributedDiscount);
            Assert.Equal(-original.LineTotal, cancel.LineTotal);
        }

        // Quickstart numbers: A 7,20 € gross becomes −7,20 € while the line discount stays +1,00 € (positive, sign follows the count); B 9,00 € becomes −9,00 €.
        Assert.Equal((-7.20m, 1.00m, -0.80m), (negated[0].LineTotal, negated[0].LineDiscount, negated[0].DistributedDiscount));
        Assert.Equal(-9.00m, negated[1].LineTotal);
    }

    [Fact]
    public async Task Cancel_NegatesTheTaxTotals_OfTheOriginal()
    {
        var sold = await SellBasketAsync();
        var cancellation = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var originals = await PosTestData.TaxTotalsAsync(_factory, sold.SaleId);
        var negated = await PosTestData.TaxTotalsAsync(_factory, cancellation);
        Assert.Equal(originals.Count, negated.Count);
        foreach (var original in originals)
        {
            var cancel = Assert.Single(negated, t => t.TaxRateId == original.TaxRateId);
            Assert.Equal((-original.Gross, -original.Net, -original.Tax), (cancel.Gross, cancel.Net, cancel.Tax));
        }
    }

    [Fact]
    public async Task Cancel_ChangesTheBalanceAndTheTurnover_ByTheNegatedTotal()
    {
        var sold = await SellBasketAsync();
        var before = await PosTestData.StateAsync(_factory, sold.Setup.RegisterId);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var after = await PosTestData.StateAsync(_factory, sold.Setup.RegisterId);
        Assert.Equal(before.Balance - 16.20m, after.Balance);
        Assert.Equal(before.Turnover - 16.20m, after.Turnover);
        Assert.Equal(before.LastNumber + 1, after.LastNumber);
        Assert.Equal(after.Balance, (await ArticleApi.ReadJson(response)).GetProperty("balanceAfter").GetDecimal());
    }

    [Fact]
    public async Task Cancel_RestoresTheStock_ByASaleMovementWithStornoReason_AtTheOriginalLocation()
    {
        var sold = await SellBasketAsync();
        Assert.Equal(3m, await PosTestData.StockOfAsync(_factory, sold.Article, sold.Setup.LocationId));
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(5m, await PosTestData.StockOfAsync(_factory, sold.Article, sold.Setup.LocationId));
        Assert.Equal(5m, await PosTestData.StockOfAsync(_factory, sold.Book, sold.Setup.LocationId));

        var movementId = (await ArticleApi.ReadJson(response)).GetProperty("stockMovementId").GetGuid();
        var movement = await PosTestData.MovementAsync(_factory, movementId);
        Assert.Equal((byte)4, movement.Type);
        Assert.Equal(MovementReason.ReversalId, movement.ReasonId);
        Assert.Equal(sold.Setup.LocationId, movement.SourceLocationId);
    }

    [Fact]
    public async Task Cancel_RecordedAgainWithTheSameId_Answers200_WithoutASecondBooking()
    {
        var sold = await SellBasketAsync();
        using var client = _api.As(Caller.User);
        var cancellation = Guid.CreateVersion7();
        var first = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation);
        var balance = (await PosTestData.StateAsync(_factory, sold.Setup.RegisterId)).Balance;

        var repeat = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(balance, (await PosTestData.StateAsync(_factory, sold.Setup.RegisterId)).Balance);
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM RegisterTransactions WHERE CancelsTransactionId = @s", ("@s", sold.SaleId)));
    }

    [Fact]
    public async Task SecondCancellation_IsRefused_WithAlreadyCancelled_NamingTheCancellation()
    {
        var sold = await SellBasketAsync();
        using var client = _api.As(Caller.User);
        var cancellation = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation)).StatusCode);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal("alreadyCancelled", json.GetProperty("code").GetString());
        Assert.Equal(cancellation, json.GetProperty("cancellation").GetProperty("id").GetGuid());
        Assert.Equal(sold.SaleNumber + 1, json.GetProperty("cancellation").GetProperty("number").GetInt32());
    }

    [Fact]
    public async Task CancellationOfACancellation_IsRefused_WithIsCancellation()
    {
        var sold = await SellBasketAsync();
        using var client = _api.As(Caller.User);
        var cancellation = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, cancellation)).StatusCode);

        var response = await CancelAsync(client, sold.Setup.RegisterId, cancellation, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("isCancellation", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CancellationOfADeposit_IsRefused_WithNotASale()
    {
        var sold = await SellBasketAsync();
        var dayId = (await PosTestData.TransactionAsync(_factory, sold.SaleId)).DayId;
        var deposit = await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, Reason) " +
            "VALUES (@id, @r, 50, 3, @d, SYSDATETIMEOFFSET(), @by, 'Test', 10.00, 10.00, 'Wechselgeld')",
            ("@id", Guid.NewGuid()), ("@r", sold.Setup.RegisterId), ("@d", dayId), ("@by", Guid.NewGuid()));
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, deposit, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notASale", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task BalanceBelowTheTotal_IsRefused_WithInsufficientCash_NamingTheBalance()
    {
        var sold = await SellBasketAsync();
        await PosTestData.SetBalanceAsync(_factory, sold.Setup.RegisterId, 10.00m);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal("insufficientCash", json.GetProperty("code").GetString());
        Assert.Equal(10.00m, Money(json, "available"));
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, sold.Setup.RegisterId) - 1);
    }

    [Fact]
    public async Task InactiveLocation_IsRefused_WithLocationInactive_NamingIt()
    {
        var sold = await SellBasketAsync();
        var name = await PosTestData.ScalarAsync<string>(_factory, "SELECT Name FROM StockLocations WHERE Id = @l", ("@l", sold.Setup.LocationId));
        await PosTestData.ExecuteAsync(_factory, "UPDATE StockLocations SET IsActive = 0 WHERE Id = @l", ("@l", sold.Setup.LocationId));
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal("locationInactive", json.GetProperty("code").GetString());
        Assert.Equal(name, json.GetProperty("location").GetString());
    }

    [Fact]
    public async Task DeactivatedArticles_DoNotBlockTheCancellation()
    {
        var sold = await SellBasketAsync();
        await PosTestData.SetArticleActiveAsync(_factory, sold.Article, false);
        await PosTestData.SetArticleActiveAsync(_factory, sold.Book, false);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task ClosedOriginalDay_IsRecordedOnToday_AndTheClosedDayStaysUnchanged()
    {
        var sold = await SellBasketAsync();
        var originalDay = (await PosTestData.TransactionAsync(_factory, sold.SaleId)).DayId;
        var yesterday = PosTestData.Today(_factory).AddDays(-1).ToDateTime(TimeOnly.MinValue);
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterDays SET Date = @d, Status = 2 WHERE Id = @id",
            ("@d", yesterday), ("@id", originalDay));
        await PosTestData.SetOpenDayAsync(_factory, sold.Setup.RegisterId, null);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(Today(_factory), (await ArticleApi.ReadJson(response)).GetProperty("businessDay").GetString());
        Assert.Equal((byte)2, await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE Id = @id", ("@id", originalDay)));
    }

    [Fact]
    public async Task SaleWithCardPart_IsRefused_WithCardRefundFailed_NotRefundable_AndNothingChanges()
    {
        var sold = await SellBasketAsync();

        // Turn the stored sale into a card-only sale (cash part 0, card part = total); the refund path does not exist yet.
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CardAmount = Total, Amount = 0, PaymentMethod = 2, Given = NULL, Change = NULL WHERE Id = @id",
            ("@id", sold.SaleId));
        var before = await PosTestData.StateAsync(_factory, sold.Setup.RegisterId);
        var count = await PosTestData.CountTransactionsAsync(_factory, sold.Setup.RegisterId);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal("cardRefundFailed", json.GetProperty("code").GetString());
        Assert.Equal("notRefundable", json.GetProperty("detail").GetProperty("code").GetString());
        Assert.Equal(before, await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal(count, await PosTestData.CountTransactionsAsync(_factory, sold.Setup.RegisterId));
    }

    [Fact]
    public async Task ClosedToday_IsRefused_WithDayClosed()
    {
        var sold = await SellBasketAsync();
        var today = (await PosTestData.TransactionAsync(_factory, sold.SaleId)).DayId;
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterDays SET Status = 2 WHERE Id = @id", ("@id", today));
        await PosTestData.SetOpenDayAsync(_factory, sold.Setup.RegisterId, null);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("dayClosed", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task EarlierDayStillOpen_IsRefused_WithDayNotClosed_NamingTheDay()
    {
        var sold = await SellBasketAsync();
        var yesterday = PosTestData.Today(_factory).AddDays(-1);
        var day = await PosTestData.SeedDayAsync(_factory, sold.Setup.RegisterId, yesterday);
        await PosTestData.SetOpenDayAsync(_factory, sold.Setup.RegisterId, day);
        using var client = _api.As(Caller.User);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal("dayNotClosed", json.GetProperty("code").GetString());
        Assert.Equal(yesterday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), json.GetProperty("date").GetString());
    }

    [Fact]
    public async Task QuickstartScenario8_TheCancellationTakesNumberFour()
    {
        // Numbers 1 and 3 are other sales of the register; sale 2 is the basket of SellBasketAsync and is cancelled as 4.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var other = await SaleApi.SeedArticleAsync(_factory, 20m);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(other, 1m, 9.90m)))).StatusCode);
        var id = Guid.CreateVersion7();
        var basket = SaleApi.Sale(id, SaleApi.Line(article, 2m, 4.50m, lineDiscount: 1.00m), SaleApi.Line(book, 1m, 10.00m));
        basket["discount"] = new JsonObject { ["kind"] = "percent", ["value"] = 10 };
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, basket)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(other, 1m, 9.90m)))).StatusCode);

        var response = await CancelAsync(client, setup.RegisterId, id, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(4, (await ArticleApi.ReadJson(response)).GetProperty("number").GetInt32());
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task CancelSale_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var sold = await SellBasketAsync();
        using var client = _api.As(caller);

        var response = await CancelAsync(client, sold.Setup.RegisterId, sold.SaleId, Guid.CreateVersion7());

        Assert.Equal(expected, response.StatusCode);
    }
}
