using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The refusals of a sale (FR-028, FR-030, data-model "Refusal codes", research R6): one 409 <c>PosRefusal</c> code per case, a 400 for a
/// given amount below the total, 413 above 64 KB and 415 for another media type. Nothing is recorded in any refusal: no number is used,
/// the balance and the stock do not move, no movement is created. Written before <c>SaleEndpoints</c> exists (T065): every case is red.
/// </summary>
public sealed class SaleRefusalTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleRefusalTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static JsonObject OneCandle(Guid article, decimal count = 1m, decimal price = 4.50m) =>
        SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(article, count, price));

    /// <summary>A 409 with the expected <c>code</c>; returns the problem body for the members of the case.</summary>
    private static async Task<JsonElement> AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    /// <summary>Nothing was recorded: the register state, no transaction, no sale movement, the stock as before.</summary>
    private async Task AssertNothingRecordedAsync(SaleApi.PosSetup setup, Guid article, decimal stockBefore, decimal balanceBefore = 0m)
    {
        Assert.Equal((balanceBefore, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(0, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
        Assert.Equal(stockBefore, await PosTestData.StockOfAsync(_factory, article, setup.LocationId));
    }

    [Fact]
    public async Task DeactivatedRegister_IsRefused_WithRegisterInactive()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SeedStockAsync(_factory, candle, setup.LocationId, 2m);
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, false);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle));

        await AssertRefusedAsync(response, "registerInactive");
        await AssertNothingRecordedAsync(setup, candle, 2m);
    }

    [Fact]
    public async Task ClosedToday_IsRefused_WithDayClosed()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory), status: 2);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle));

        await AssertRefusedAsync(response, "dayClosed");
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task EarlierDayStillOpen_IsRefused_WithDayNotClosedNamingTheDay()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var yesterday = PosTestData.Today(_factory).AddDays(-1);
        var day = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, yesterday);
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, day);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle));

        var json = await AssertRefusedAsync(response, "dayNotClosed");
        Assert.Equal(yesterday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), json.GetProperty("date").GetString());
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task DeactivatedArticle_IsRefused_WithArticleInactive_NamingIt()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        const string name = "Altware Duftkerze";
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m, name);
        await PosTestData.SetArticleActiveAsync(_factory, candle, false);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle));

        var json = await AssertRefusedAsync(response, "articleInactive");
        Assert.Equal(candle, json.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(name, json.GetProperty("article").GetProperty("name").GetString());
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task DeletedArticle_IsRefused_WithArticleDeleted()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.DeleteArticleAsync(_factory, candle);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle));

        await AssertRefusedAsync(response, "articleDeleted");
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task NegativeTotalBeyondTheCash_IsRefused_WithTheAvailableCash()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 5.00m);
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(book, count: -1m, price: 9.90m));

        var json = await AssertRefusedAsync(response, "insufficientCash");
        Assert.Equal(5.00m, json.GetProperty("available").GetDecimal());
        await AssertNothingRecordedAsync(setup, book, 0m, balanceBefore: 5.00m);
    }

    [Fact]
    public async Task GivenBelowTheTotal_IsAValidationError_WithBelowTotal()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        var body = SaleApi.WithGiven(OneCandle(candle, price: 9.90m), 9.89m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("belowTotal", ArticleApi.Errors(await ArticleApi.ReadJson(response), "given"));
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task BodyAbove64Kb_IsRefused_With413()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        var body = OneCandle(candle);
        body["padding"] = new string('x', SaleApi.BodyLimitBytes + 1024);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task NotJson_IsRefused_With415()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        var content = new StringContent(OneCandle(candle).ToJsonString(), Encoding.UTF8, "text/plain");

        var response = await client.PostAsync(SaleApi.SalesUrl(setup.RegisterId), content);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        await AssertNothingRecordedAsync(setup, candle, 0m);
    }

    [Fact]
    public async Task RefusedSale_ConsumesNoNumber_TheNextSaleIsNumberOne()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, false);
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Conflict, (await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle))).StatusCode);
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, true);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, OneCandle(candle));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, (await ArticleApi.ReadJson(response)).GetProperty("number").GetInt32());
    }
}
