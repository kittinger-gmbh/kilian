using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The details of a transaction carry the customer link (feature 015, FR-032, contract <c>RegisterTransactionDetails.customer</c>): the
/// customer with level name, percent and the customer discount total, and per line the source (<c>customer</c> or <c>entered</c>) and the
/// percent. A cancellation shows the same link. Written before <c>getRegisterTransaction</c> returns the fields: red until T072.
/// </summary>
public sealed class CustomerTransactionDetailsTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CustomerTransactionDetailsTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    [Fact]
    public async Task Details_OfACustomerSale_ShowTheCustomerLevelAndLineSources()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Ofen"));
        var other = await SaleApi.SeedArticleAsync(_factory, 10m, SaleApi.UniqueName("Buch"));
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, "Hanna", SaleApi.UniqueName("Details"), CustomerApi.NextSeededCard());
        var id = Guid.CreateVersion7();
        var defaulted = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var entered = CustomerSaleApi.WithCustomerFields(SaleApi.Line(other, 1m, 50.00m), 15m, "entered", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, defaulted, entered), customer, 10m, "Stammkunde");
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 132.50m))).StatusCode);

        var response = await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await ArticleApi.ReadJson(response);
        var link = details.GetProperty("customer");
        Assert.Equal(customer.ToString(), link.GetProperty("id").GetString());
        Assert.Contains("Details", link.GetProperty("displayName").GetString());
        Assert.Equal("Stammkunde", link.GetProperty("discountLevelName").GetString());
        Assert.Equal(10m, link.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(10.00m, link.GetProperty("customerDiscount").GetDecimal());
        var lines = details.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal("customer", lines[0].GetProperty("lineDiscountSource").GetString());
        Assert.Equal(10m, lines[0].GetProperty("lineDiscountPercent").GetDecimal());
        Assert.Equal("entered", lines[1].GetProperty("lineDiscountSource").GetString());
        Assert.Equal(15m, lines[1].GetProperty("lineDiscountPercent").GetDecimal());
    }

    [Fact]
    public async Task Details_OfASaleWithoutCustomer_HaveNoCustomerLink()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Tisch"));
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(SaleApi.Sale(id, SaleApi.Line(article, 1m, 9.90m)), 9.90m))).StatusCode);

        var details = await ArticleApi.ReadJson(await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, id)));

        Assert.Equal(JsonValueKind.Null, details.GetProperty("customer").ValueKind);
    }

    [Fact]
    public async Task Details_OfACancellation_ShowTheSameCustomerLink()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Vorhang"));
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, "Ines", SaleApi.UniqueName("Storno"), CustomerApi.NextSeededCard());
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m);
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 90.00m))).StatusCode);
        var cancellation = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/transactions/{id}/cancel", SaleApi.Content(new System.Text.Json.Nodes.JsonObject { ["id"] = cancellation.ToString() }))).StatusCode);

        var details = await ArticleApi.ReadJson(await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, cancellation)));

        Assert.Equal(customer.ToString(), details.GetProperty("customer").GetProperty("id").GetString());
        Assert.Equal(10m, details.GetProperty("customer").GetProperty("discountPercent").GetDecimal());
    }
}
