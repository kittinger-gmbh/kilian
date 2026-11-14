using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The transaction discount of a sale (FR-020 to FR-022, FR-031, research R7): a percentage or an amount is recomputed on the server, the
/// discount is distributed over the lines by largest remainder (FR-021) for tax and turnover, the discount fields are stored, tax totals
/// come from the discounted gross, and a basket with return lines refuses any discount (<c>withReturns</c>). Quickstart scenario 6 is the
/// first test. Written before the discount of <c>SaleRecorder</c> is complete (T120): the cases that check the stored fields or the
/// validation through <c>SaleDocument</c> are red until then.
/// </summary>
public sealed class SaleDiscountTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleDiscountTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static JsonObject Discount(string kind, decimal value) => new() { ["kind"] = kind, ["value"] = JsonValue.Create(value) };

    private static JsonObject WithDiscount(JsonObject sale, string kind, decimal value)
    {
        sale["discount"] = Discount(kind, value);
        return sale;
    }

    private static decimal Money(System.Text.Json.JsonElement element, string property) => element.GetProperty(property).GetDecimal();

    /// <summary>The discount fields of a stored transaction: kind (1 amount, 2 percent), value, resulting euros (SQL).</summary>
    private static async Task<(byte? Kind, decimal? Value, decimal? Amount)> StoredDiscountAsync(KilianFactory factory, Guid transactionId)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DiscountKind, DiscountValue, DiscountAmount FROM RegisterTransactions WHERE Id = @t";
        command.Parameters.AddWithValue("@t", transactionId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (
            reader.IsDBNull(0) ? null : reader.GetByte(0),
            reader.IsDBNull(1) ? null : reader.GetDecimal(1),
            reader.IsDBNull(2) ? null : reader.GetDecimal(2));
    }

    [Fact]
    public async Task QuickstartScenario6_TenPercentOfThirtyEuros_DistributesAndTaxesPerRate()
    {
        // Duftkerze 20,00 € (20 %) + Kochbuch 10,00 € (10 %); 10 % transaction discount = 3,00 €.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Duftkerze"));
        var book = await SaleApi.SeedArticleAsync(_factory, 10m, SaleApi.UniqueName("Kochbuch"));
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var sale = WithDiscount(
            SaleApi.Sale(id, SaleApi.Line(candle, 1m, 20.00m), SaleApi.Line(book, 1m, 10.00m)),
            "percent",
            10m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 30.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(30.00m, Money(json, "subtotal"));
        Assert.Equal(27.00m, Money(json, "total"));
        Assert.Equal(27.00m, Money(json, "balanceAfter"));
        Assert.Equal("percent", json.GetProperty("discount").GetProperty("kind").GetString());
        Assert.Equal(10m, Money(json.GetProperty("discount"), "value"));
        Assert.Equal(3.00m, Money(json.GetProperty("discount"), "amount"));

        var lines = await PosTestData.SaleLinesAsync(_factory, id);
        Assert.Equal((2.00m, 18.00m), (lines[0].DistributedDiscount, lines[0].LineTotal));
        Assert.Equal((1.00m, 9.00m), (lines[1].DistributedDiscount, lines[1].LineTotal));

        var taxes = await PosTestData.TaxTotalsAsync(_factory, id);
        var twenty = taxes.Single(t => t.TaxRate == 20m);
        Assert.Equal((18.00m, 15.00m, 3.00m), (twenty.Gross, twenty.Net, twenty.Tax));
        var ten = taxes.Single(t => t.TaxRate == 10m);
        Assert.Equal((9.00m, 8.18m, 0.82m), (ten.Gross, ten.Net, ten.Tax));
    }

    [Fact]
    public async Task Discount_IsStored_WithKindValueAndResultingAmount()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, WithDiscount(SaleApi.Sale(id, SaleApi.Line(candle, 2m, 15.00m)), "percent", 10m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(((byte?)2, (decimal?)10m, (decimal?)3.00m), await StoredDiscountAsync(_factory, id));
    }

    [Fact]
    public async Task AmountDiscount_IsStoredAsAmount_AndDistributedByLargestRemainder()
    {
        // 5,00 € over 20,00 € and 10,00 €: exact shares 3,333… and 1,666…; the missing cent goes to the larger fraction (second line).
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var sale = WithDiscount(SaleApi.Sale(id, SaleApi.Line(candle, 1m, 20.00m), SaleApi.Line(book, 1m, 10.00m)), "amount", 5.00m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(25.00m, (await ArticleApi.ReadJson(response)).GetProperty("total").GetDecimal());
        Assert.Equal(((byte?)1, (decimal?)5.00m, (decimal?)5.00m), await StoredDiscountAsync(_factory, id));
        var lines = await PosTestData.SaleLinesAsync(_factory, id);
        Assert.Equal((3.33m, 1.67m), (lines[0].DistributedDiscount, lines[1].DistributedDiscount));
        Assert.Equal(5.00m, lines.Sum(l => l.DistributedDiscount));
    }

    [Fact]
    public async Task OneCentOverEqualLines_GoesToTheFirstLineInBasketOrder()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var first = await SaleApi.SeedArticleAsync(_factory, 20m);
        var second = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var sale = WithDiscount(SaleApi.Sale(id, SaleApi.Line(first, 1m, 10.00m), SaleApi.Line(second, 1m, 10.00m)), "amount", 0.01m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var lines = await PosTestData.SaleLinesAsync(_factory, id);
        Assert.Equal((0.01m, 0.00m), (lines[0].DistributedDiscount, lines[1].DistributedDiscount));
        Assert.Equal((9.99m, 10.00m), (lines[0].LineTotal, lines[1].LineTotal));
        Assert.Equal(19.99m, (await ArticleApi.ReadJson(response)).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task PercentDiscount_IsRoundedToWholeCents()
    {
        // 10 % of 9,99 € = 0,999 € → 1,00 €.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, WithDiscount(SaleApi.Sale(id, SaleApi.Line(candle, 1m, 9.99m)), "percent", 10m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(1.00m, json.GetProperty("discount").GetProperty("amount").GetDecimal());
        Assert.Equal(8.99m, json.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task DiscountWithReturnLine_IsRefused_WithWithReturns()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var sale = WithDiscount(SaleApi.Sale(id, SaleApi.Line(candle, 2m, 9.90m), SaleApi.Line(book, -1m, 9.90m)), "percent", 10m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ArticleApi.ReadJson(response)).GetProperty("errors").GetProperty("discount");
        Assert.Contains("withReturns", errors.EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task AmountDiscountAboveTheSubtotal_IsRefused_WithExceedsSubtotal()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        var sale = WithDiscount(SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 9.90m)), "amount", 9.91m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, sale);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ArticleApi.ReadJson(response)).GetProperty("errors").GetProperty("discount");
        Assert.Contains("exceedsSubtotal", errors.EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task GivenBelowTheDiscountedTotal_IsBelowTotal()
    {
        // 10 % of 30,00 € → 27,00 €; 20,00 € handed over is not enough.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);
        using var client = _api.As(Caller.User);
        var sale = WithDiscount(SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 20.00m), SaleApi.Line(book, 1m, 10.00m)), "percent", 10m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 20.00m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ArticleApi.ReadJson(response)).GetProperty("errors").GetProperty("given");
        Assert.Contains("belowTotal", errors.EnumerateArray().Select(e => e.GetString()));
    }
}
