using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Cancelling a customer sale (feature 015, FR-030, US2-11): the cancellation is linked to the same customer with the same snapshot (level
/// name, percent, default sum) and the same per-line percent, source and eligibility; it does not move <c>Customers.LastSaleAt</c>; a
/// cancellation still works after the customer was anonymised, and the link to the anonymised record stays. Written before the cancellation
/// copies the customer: red until T071.
/// </summary>
public sealed class CancelSaleCustomerTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CancelSaleCustomerTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static string CancelUrl(Guid registerId, Guid transactionId) => $"/api/pos/registers/{registerId}/transactions/{transactionId}/cancel";

    private static JsonObject CancelBody(Guid id) => new() { ["id"] = id.ToString() };

    /// <summary>A customer sale: 100,00 € with the 10 % default on the line, linked to the customer at 10 %. Returns the sale id.</summary>
    private async Task<(SaleApi.PosSetup Setup, Guid Customer, Guid Sale)> SellToCustomerAsync(string level = "Stammkunde")
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Lampe"));
        var customer = await CustomerTestData.SeedCustomerAsync(_factory, "Frieda", SaleApi.UniqueName("Kunde"), CustomerApi.NextSeededCard());
        var id = Guid.CreateVersion7();
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 100.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(id, line), customer, 10m, level);
        using var client = _api.As(Caller.User);
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(sale, 90.00m));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (setup, customer, id);
    }

    [Fact]
    public async Task Cancellation_IsLinkedToTheSameCustomer_WithTheSameSnapshot()
    {
        var (setup, customer, sale) = await SellToCustomerAsync();
        var cancellation = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await client.PostAsync(CancelUrl(setup.RegisterId, sale), SaleApi.Content(CancelBody(cancellation)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var original = await CustomerSaleApi.SnapshotAsync(_factory, sale);
        var copied = await CustomerSaleApi.SnapshotAsync(_factory, cancellation);
        Assert.NotNull(copied);
        Assert.Equal(customer, copied.CustomerId);
        Assert.Equal(original!.LevelName, copied.LevelName);
        Assert.Equal(original.Percent, copied.Percent);
        Assert.Equal(original.Amount, copied.Amount);

        var lines = await CustomerSaleApi.LinesAsync(_factory, cancellation);
        var line = Assert.Single(lines);
        Assert.Equal(10m, line.Percent);
        Assert.Equal(CustomerSaleApi.SourceCustomer, line.Source);
        Assert.True(line.Eligible);
    }

    [Fact]
    public async Task Cancellation_DoesNotMoveLastSaleAt()
    {
        var (setup, customer, sale) = await SellToCustomerAsync();
        var lastSaleAt = await CustomerSaleApi.LastSaleAtAsync(_factory, customer);
        Assert.NotNull(lastSaleAt);
        _factory.Time.Advance(TimeSpan.FromMinutes(5));
        using var client = _api.As(Caller.User);

        var response = await client.PostAsync(CancelUrl(setup.RegisterId, sale), SaleApi.Content(CancelBody(Guid.CreateVersion7())));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(lastSaleAt, await CustomerSaleApi.LastSaleAtAsync(_factory, customer));
    }

    [Fact]
    public async Task Cancellation_AfterTheCustomerWasAnonymised_StaysLinkedToTheAnonymisedRecord()
    {
        var (setup, customer, sale) = await SellToCustomerAsync();
        await CustomerSaleApi.AnonymiseAsync(_factory, customer);
        var cancellation = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);

        var response = await client.PostAsync(CancelUrl(setup.RegisterId, sale), SaleApi.Content(CancelBody(cancellation)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var copied = await CustomerSaleApi.SnapshotAsync(_factory, cancellation);
        Assert.Equal(customer, copied!.CustomerId);
        Assert.Equal(10m, copied.Percent);
        Assert.Equal(2, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
    }
}
