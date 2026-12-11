using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The day's "Rabatte" of the register overview with customer discounts (feature 015, US2-12, FR-032): the customer default discounts of
/// sales count like any line discount, a cancellation subtracts them as 010 does for its lines, and the receipt of the sale shows its
/// discount total. Written before the sale stores the customer defaults: red until T070 and T071.
/// </summary>
public sealed class CustomerDayFiguresTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CustomerDayFiguresTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static string OverviewUrl(Guid registerId) => $"/api/pos/registers/{registerId}/overview";

    private static string CancelUrl(Guid registerId, Guid transactionId) => $"/api/pos/registers/{registerId}/transactions/{transactionId}/cancel";

    /// <summary>A sale of 100,00 € with the customer default of 10 % on the line (10,00 € customer discount).</summary>
    private async Task<Guid> SellWithCustomerDefaultAsync(SaleApi.PosSetup setup, Guid article, HttpClient client)
    {
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, "Gisela", SaleApi.UniqueName("Rabatt"), CustomerApi.NextSeededCard());
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m);
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 90.00m));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    [Fact]
    public async Task DayRabatte_IncludeTheCustomerDefaultsOfSales_AndCancellationsSubtractThem()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Kissen"));
        using var client = _api.As(Caller.User);
        var sale = await SellWithCustomerDefaultAsync(setup, article, client);

        var before = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));
        Assert.Equal(10.00m, before.GetProperty("day").GetProperty("figures").GetProperty("discountsTotal").GetDecimal());

        var cancellation = await client.PostAsync(CancelUrl(setup.RegisterId, sale), SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));
        Assert.Equal(HttpStatusCode.Created, cancellation.StatusCode);

        var after = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));
        Assert.Equal(0.00m, after.GetProperty("day").GetProperty("figures").GetProperty("discountsTotal").GetDecimal());
    }

    [Fact]
    public async Task Receipt_OfACustomerSale_ShowsItsCustomerDiscountTotal()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Teppich"));
        using var client = _api.As(Caller.User);
        await SellWithCustomerDefaultAsync(setup, article, client);

        var overview = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));

        var receipt = overview.GetProperty("transactions").EnumerateArray().Single(t => t.GetProperty("kind").GetString() == "sale");
        Assert.Equal(10.00m, receipt.GetProperty("discountsTotal").GetDecimal());
    }
}
