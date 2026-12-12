using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// A customer that cannot be linked any more is refused at finalize and at the start of a card payment (feature 015, FR-028, FR-031, 013
/// amendment R5): <c>customerNotFound</c> for an unknown id, <c>customerInactive</c> for a deactivated or anonymised customer, both 409 as
/// <c>articleDeleted</c> in 010. A refused sale is not stored (no transaction, no stock movement, no balance change), and the idempotent retry
/// after the customer is active again behaves as in 010. Written before the refusal exists: red until T071 and T073.
/// </summary>
public sealed class SaleCustomerRefusalTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleCustomerRefusalTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static async Task<JsonElement> AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    /// <summary>A sale of one article at 20,00 € with the customer linked at 10 %, and the stock and balance it must not move.</summary>
    private static JsonObject SaleWithCustomer(Guid id, Guid article, Guid customer) =>
        CustomerSaleApi.WithCustomer(SaleApi.WithGiven(SaleApi.Sale(id, SaleApi.Line(article, 1m, 20.00m)), 20.00m), customer, 10m);

    [Fact]
    public async Task Finalize_UnknownCustomer_IsRefusedWithCustomerNotFound_AndNothingIsStored()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Ring"));
        await PosTestData.SeedStockAsync(_factory, article, setup.LocationId, 5m);
        var transactionsBefore = await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId);
        var stockBefore = await PosTestData.StockOfAsync(_factory, article, setup.LocationId);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleWithCustomer(id, article, Guid.NewGuid()));

        await AssertRefusedAsync(response, "customerNotFound");
        Assert.Equal(transactionsBefore, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(stockBefore, await PosTestData.StockOfAsync(_factory, article, setup.LocationId));
        Assert.Null(await CustomerSaleApi.SnapshotAsync(_factory, id));
    }

    [Theory]
    [InlineData("deactivated")]
    [InlineData("anonymised")]
    public async Task Finalize_InactiveCustomer_IsRefusedWithCustomerInactive_AndNothingIsStored(string status)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Kette"));
        var customer = status == "anonymised"
            ? await CustomerTestData.SeedCustomerAsync(_factory, "Clara", SaleApi.UniqueName("Inaktiv"), status: CustomerStatus.Anonymised)
            : await CustomerTestData.SeedCustomerAsync(_factory, "Clara", SaleApi.UniqueName("Inaktiv"), CustomerApi.NextSeededCard(), status: CustomerStatus.Deactivated);
        var transactionsBefore = await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleWithCustomer(id, article, customer));

        await AssertRefusedAsync(response, "customerInactive");
        Assert.Equal(transactionsBefore, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Null(await CustomerSaleApi.SnapshotAsync(_factory, id));
        Assert.Equal(0, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
    }

    [Fact]
    public async Task CardPaymentStart_UnknownCustomer_IsRefusedWithCustomerNotFound()
    {
        using var cardFactory = CardPaymentApi.NewFactory();
        var card = new CardPaymentApi(cardFactory);
        var setup = await card.SeedAsync();
        var body = CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 20.00m, cashPart: 0m);
        CustomerSaleApi.WithCustomer((JsonObject)body["sale"]!, Guid.NewGuid(), 10m);

        var response = await card.StartAsync(setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerNotFound", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(0, await card.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task CardPaymentStart_InactiveCustomer_IsRefusedWithCustomerInactive_AndNoPaymentStarts()
    {
        using var cardFactory = CardPaymentApi.NewFactory();
        var card = new CardPaymentApi(cardFactory);
        var setup = await card.SeedAsync();
        var customer = await CustomerTestData.SeedCustomerAsync(cardFactory, "Dora", SaleApi.UniqueName("Gesperrt"), CustomerApi.NextSeededCard(), status: CustomerStatus.Deactivated);
        var body = CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 20.00m, cashPart: 0m);
        CustomerSaleApi.WithCustomer((JsonObject)body["sale"]!, customer, 10m);

        var response = await card.StartAsync(setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerInactive", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(0, await card.PaymentRows(setup.RegisterId));
        Assert.Equal(0, await card.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task RetryAfterReactivation_IsStoredOnce_AsIn010()
    {
        // The refused sale keeps its client id: once the customer is active again, the first accepted attempt stores it and a repeat returns it.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Anhänger"));
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, "Emma", SaleApi.UniqueName("Pause"), CustomerApi.NextSeededCard(), status: CustomerStatus.Deactivated);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Conflict, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleWithCustomer(id, article, customer))).StatusCode);

        await CustomerSaleApi.SetStatusAsync(_factory, customer, (byte)CustomerStatus.Active);
        var first = await SaleApi.RecordAsync(client, setup.RegisterId, SaleWithCustomer(id, article, customer));
        var repeat = await SaleApi.RecordAsync(client, setup.RegisterId, SaleWithCustomer(id, article, customer));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(1, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
    }
}
