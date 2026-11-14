using System.Globalization;
using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Finalizing a sale (FR-027, FR-031 to FR-033, research R6 to R8): the numbers of the quickstart's sale scenario, copies taken at
/// finalize, tax totals per rate, the stock movement and its ledger rows, returns, zero and negative totals, and the server ignoring the
/// client's totals. Written before <c>SaleEndpoints</c> exists (T065): <c>POST /api/pos/registers/{id}/sales</c> answers 404 now, so
/// every case below is red.
/// </summary>
public sealed class SaleEndpointTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;
    private readonly StockApi _stock;

    public SaleEndpointTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
        _stock = new StockApi(factory);
    }

    private string Today => PosTestData.Today(_factory).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A register and two articles: a candle at 20 % and a cookbook at 10 %.</summary>
    private async Task<(SaleApi.PosSetup Setup, Guid Candle, Guid Book)> SeedBasketAsync()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Stumpenkerze"));
        var book = await SaleApi.SeedArticleAsync(_factory, 10m, SaleApi.UniqueName("Kochbuch"));
        return (setup, candle, book);
    }

    /// <summary>2 candles at 4,50 € with 1,00 € line discount (8,00 €) and 1,5 cookbooks at 10,00 € (15,00 €): total 23,00 €.</summary>
    private static JsonObject TwoLineSale(Guid id, Guid candle, Guid book) =>
        SaleApi.Sale(id, SaleApi.Line(candle, 2m, 4.50m, lineDiscount: 1.00m), SaleApi.Line(book, 1.5m, 10.00m));

    private static decimal Money(JsonElement element, string property) => element.GetProperty(property).GetDecimal();

    [Fact]
    public async Task FirstSale_Returns201_WithNumberOneTotalChangeAndBalance()
    {
        var (setup, candle, book) = await SeedBasketAsync();
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(TwoLineSale(id, candle, book), 50.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains(id.ToString(), response.Headers.Location?.ToString());
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(1, json.GetProperty("number").GetInt32());
        Assert.Equal(23.00m, Money(json, "subtotal"));
        Assert.Equal(23.00m, Money(json, "total"));
        Assert.Equal(23.00m, Money(json, "balanceAfter"));
        Assert.Equal(23.00m, Money(json, "turnoverAfter"));
        Assert.Equal(50.00m, Money(json, "given"));
        Assert.Equal(27.00m, Money(json, "change"));
        Assert.Equal(Today, json.GetProperty("businessDay").GetString());
        Assert.Equal(setup.RegisterId, json.GetProperty("register").GetProperty("id").GetGuid());

        // The location answers with the stored sale.
        var read = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(1, (await ArticleApi.ReadJson(read)).GetProperty("number").GetInt32());

        // State, transaction row and the business day of today (opened, status 1).
        Assert.Equal((23.00m, 1, 23.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        var row = await PosTestData.TransactionAsync(_factory, id);
        Assert.Equal((byte)1, row.Kind);
        Assert.Equal(23.00m, row.Amount);
        Assert.Equal(23.00m, row.BalanceAfter);
        Assert.Equal(23.00m, row.Total);
        Assert.Equal(23.00m, row.Subtotal);
        Assert.Equal(23.00m, row.TurnoverAfter);
        Assert.Equal(50.00m, row.Given);
        Assert.Equal(27.00m, row.Change);
        var day = await PosTestData.ScalarAsync<DateTime>(_factory, "SELECT Date FROM RegisterDays WHERE Id = @d", ("@d", row.DayId));
        Assert.Equal(PosTestData.Today(_factory), DateOnly.FromDateTime(day));
        Assert.Equal((byte)1, await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE Id = @d", ("@d", row.DayId)));
    }

    [Fact]
    public async Task SecondSale_GetsTheNextNumber_AndAddsToBalanceAndTurnover()
    {
        var (setup, candle, _) = await SeedBasketAsync();
        using var client = _api.As(Caller.User);
        await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 5.00m)));

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 3.00m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(2, json.GetProperty("number").GetInt32());
        Assert.Equal(8.00m, Money(json, "balanceAfter"));
        Assert.Equal(8.00m, Money(json, "turnoverAfter"));
        Assert.Equal((8.00m, 2, 8.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Lines_CopyNameEanTaxRateAndAccount_AtFinalize()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m, "Stumpenkerze Kopie");
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(
            id,
            SaleApi.Line(candle, 2m, 4.50m, lineDiscount: 1.00m, ean: "4006381333931")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        // The article changes afterwards; the stored line keeps what was true at finalize.
        await PosTestData.RenameArticleAsync(_factory, candle, "Umbenannt");

        var lines = await PosTestData.SaleLinesAsync(_factory, id);
        var line = Assert.Single(lines);
        Assert.Equal(0, line.Position);
        Assert.Equal(candle, line.ArticleId);
        Assert.Equal("Stumpenkerze Kopie", line.ArticleName);
        Assert.Equal("4006381333931", line.Ean);
        Assert.Equal(2m, line.Count);
        Assert.Equal(4.50m, line.UnitPrice);
        Assert.Equal(1.00m, line.LineDiscount);
        Assert.Equal(0m, line.DistributedDiscount);
        Assert.Equal(8.00m, line.LineTotal);
        Assert.Equal(20m, line.TaxRate);
        Assert.Equal(await SaleApi.TaxRateIdAsync(_factory, 20m), line.TaxRateId);
        Assert.Equal(await PosTestData.ProceedsAccountOfArticleAsync(_factory, candle), line.AccountId);
    }

    [Fact]
    public async Task TaxTotals_PerRate_AreFromTheGrossAndSumToTheTotal()
    {
        var (setup, candle, book) = await SeedBasketAsync();
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, TwoLineSale(id, candle, book));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        var totals = json.GetProperty("taxTotals").EnumerateArray().ToDictionary(t => t.GetProperty("taxRate").GetDecimal());
        // 20 %: gross 8,00 → tax 8,00 × 20 ÷ 120 = 1,33 (rounded), net 6,67. 10 %: gross 15,00 → tax 1,36, net 13,64.
        Assert.Equal((8.00m, 6.67m, 1.33m), (Money(totals[20m], "gross"), Money(totals[20m], "net"), Money(totals[20m], "tax")));
        Assert.Equal((15.00m, 13.64m, 1.36m), (Money(totals[10m], "gross"), Money(totals[10m], "net"), Money(totals[10m], "tax")));
        Assert.Equal(23.00m, totals.Values.Sum(t => Money(t, "gross")));

        var stored = await PosTestData.TaxTotalsAsync(_factory, id);
        Assert.Equal(2, stored.Count);
        Assert.Equal(23.00m, stored.Sum(t => t.Gross));
        Assert.Equal(stored.Sum(t => t.Gross), stored.Sum(t => t.Net + t.Tax));
    }

    [Fact]
    public async Task Sale_RecordsOneFinalizedSaleMovement_WithTheVerkaufReason_AndTheLedgerRows()
    {
        var (setup, candle, book) = await SeedBasketAsync();
        await PosTestData.SeedStockAsync(_factory, candle, setup.LocationId, 5m);
        await PosTestData.SeedStockAsync(_factory, book, setup.LocationId, 3m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, TwoLineSale(id, candle, book));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var movementId = (await PosTestData.TransactionAsync(_factory, id)).StockMovementId;
        Assert.NotNull(movementId);
        Assert.Equal(movementId, (await ArticleApi.ReadJson(response)).GetProperty("stockMovementId").GetGuid());

        var movement = await PosTestData.MovementAsync(_factory, movementId.Value);
        Assert.Equal((byte)4, movement.Type);
        Assert.Equal("finalized", await _stock.StatusOf(movementId.Value));
        Assert.Equal(MovementReason.SaleId, movement.ReasonId);
        Assert.Equal(setup.LocationId, movement.SourceLocationId);
        Assert.Equal<DateTimeOffset?>(await PosTestData.ScalarAsync<DateTimeOffset>(_factory, "SELECT RecordedAt FROM RegisterTransactions WHERE Id = @t", ("@t", id)), movement.EffectiveAt);
        Assert.Equal(2, await _stock.LineCount(movementId.Value));

        // The ledger: one row per article, negative delta at the register's location (research R8).
        var entries = (await _stock.Entries(movementId.Value)).ToDictionary(e => e.ArticleId, e => e.Delta);
        Assert.Equal(-2m, entries[candle]);
        Assert.Equal(-1.5m, entries[book]);
        Assert.Equal(3m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
        Assert.Equal(1.5m, await PosTestData.StockOfAsync(_factory, book, setup.LocationId));
        Assert.Equal(1, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
    }

    [Fact]
    public async Task Sale_MayMakeStockNegative()
    {
        var (setup, candle, _) = await SeedBasketAsync();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 4.50m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(-1m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
    }

    [Fact]
    public async Task ReturnLine_RaisesStock_AndPaysOut_WhileTheCashSuffices()
    {
        var (setup, candle, _) = await SeedBasketAsync();
        await PosTestData.SeedStockAsync(_factory, candle, setup.LocationId, 1m);
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 20.00m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(candle, -2m, 4.50m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(-9.00m, Money(json, "total"));
        Assert.Equal(11.00m, Money(json, "balanceAfter"));
        Assert.Equal("sale", json.GetProperty("kind").GetString());
        var row = await PosTestData.TransactionAsync(_factory, id);
        Assert.Equal(-9.00m, row.Amount);
        Assert.Equal(11.00m, row.BalanceAfter);
        Assert.Equal(3m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
    }

    [Fact]
    public async Task ZeroTotal_IsAllowed_AndMovesNoCash()
    {
        var (setup, candle, _) = await SeedBasketAsync();
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m, lineDiscount: 4.50m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0m, Money(await ArticleApi.ReadJson(response), "total"));
        Assert.Equal(0m, (await PosTestData.TransactionAsync(_factory, id)).Amount);
        Assert.Equal((0m, 1, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task ClientTotals_AreIgnored_TheServerComputesEverything()
    {
        var (setup, candle, book) = await SeedBasketAsync();
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var body = TwoLineSale(id, candle, book);
        body["total"] = JsonValue.Create(1.00m);
        body["subtotal"] = JsonValue.Create(1.00m);
        body["balanceAfter"] = JsonValue.Create(0.01m);
        body["taxTotals"] = new JsonArray();

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(23.00m, Money(await ArticleApi.ReadJson(response), "total"));
        Assert.Equal(23.00m, (await PosTestData.TransactionAsync(_factory, id)).Total);
    }

    [Fact]
    public async Task UnitPrice_IsKeptAsSent_NotTheCurrentArticlePrice()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m); // selling price 9,90 €
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(4.50m, (await PosTestData.SaleLinesAsync(_factory, id)).Single().UnitPrice);
        Assert.Equal(4.50m, Money(await ArticleApi.ReadJson(response), "total"));
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("99999.99")]
    public async Task UnitPrice_AtTheEdgesOfTheRange_IsAccepted(string price)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        var amount = decimal.Parse(price, CultureInfo.InvariantCulture);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, amount)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(amount, Money(await ArticleApi.ReadJson(response), "total"));
    }

    [Fact]
    public async Task UnknownRegister_Returns404()
    {
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, Guid.CreateVersion7(), SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 4.50m)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
