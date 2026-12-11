using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Races of erasing a customer (feature 015, US5, research R6, FR-043, FR-044): anonymise against a sale that links the customer, delete
/// against a sale that links the customer, and two parallel anonymise requests. The sale and the erasure both lock the customer row
/// (lock order register, register state, customer, articles, location), so exactly one of the outcomes below happens, never an orphaned
/// link, never a sale for a customer anonymised before its commit, never two <c>Anonymised</c> entries. Written before the endpoints (T094).
/// </summary>
public sealed class CustomerEraseRaceTests : IClassFixture<KilianFactory>
{
    private const int Rounds = 4;
    private const string AnonymisedEvent = "13";

    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CustomerEraseRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
        _ = factory.CreateClient();
    }

    private async Task<HttpResponseMessage> SellAsync(Guid registerId, Guid customer, Guid article)
    {
        using var client = _api.As(Caller.User);
        var line = CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 20.00m), 10m, "customer", true);
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(Guid.CreateVersion7(), line), customer, 10m);
        return await SaleApi.RecordAsync(client, registerId, sale);
    }

    private async Task<(HttpStatusCode Status, string? Code)> EraseAsync(Guid id, string etag, bool anonymise)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var method = anonymise ? HttpMethod.Post : HttpMethod.Delete;
        var url = anonymise ? $"{Url}/{id}/anonymise" : $"{Url}/{id}";
        var response = await client.SendAsync(Request(method, url, etag));
        string? code = null;
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            code = (await ReadJson(response)).GetProperty("code").GetString();
        }

        return (response.StatusCode, code);
    }

    private async Task<string> ETagOf(Guid id)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private Task<int> CustomerRows(Guid id) =>
        Scalar<int>(_factory, "SELECT COUNT(*) FROM Customers WHERE Id = @id", ("@id", id));

    private Task<byte> StatusOf(Guid id) =>
        Scalar<byte>(_factory, "SELECT Status FROM Customers WHERE Id = @id", ("@id", id));

    private Task<int> OrphanedLinks() =>
        Scalar<int>(_factory, "SELECT COUNT(*) FROM RegisterTransactions t WHERE t.CustomerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM Customers c WHERE c.Id = t.CustomerId)");

    [Fact]
    public async Task AnonymiseRacingASale_IsOneOrTheOther_NeverASaleForAnAnonymisedCustomer()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Kerze"));
            var (customer, _) = await SeedWithCard(_factory, "Race", SaleApi.UniqueName("Kunde"));
            await CustomerTestData.SeedSaleForCustomerAsync(_factory, customer);
            var etag = await ETagOf(customer);

            var sale = SellAsync(setup.RegisterId, customer, article);
            var erase = EraseAsync(customer, etag, anonymise: true);
            await Task.WhenAll(sale, erase);

            var response = await sale;
            var (status, code) = await erase;
            if (response.StatusCode == HttpStatusCode.Created)
            {
                // The sale took the customer lock first and changed the row version: the stale anonymise is refused, or (if the
                // anonymise got its lock after the commit with a fresh version, which cannot happen) it ran after the sale.
                Assert.Equal(HttpStatusCode.PreconditionFailed, status);
                Assert.Equal(2, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
                Assert.Equal((byte)1, await StatusOf(customer));
            }
            else
            {
                // The anonymisation committed first: the sale is refused in full.
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("customerInactive", (await ReadJson(response)).GetProperty("code").GetString());
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.Null(code);
                Assert.Equal(1, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
                Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
                Assert.Equal((byte)3, await StatusOf(customer));
            }
        }
    }

    [Fact]
    public async Task DeleteRacingASale_EitherDeletesWithoutALink_OrIsRefused_NeverAnOrphanedLink()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Vase"));
            var (customer, _) = await SeedWithCard(_factory, "Race", SaleApi.UniqueName("Kunde"));
            var etag = await ETagOf(customer);

            var sale = SellAsync(setup.RegisterId, customer, article);
            var erase = EraseAsync(customer, etag, anonymise: false);
            await Task.WhenAll(sale, erase);

            var response = await sale;
            var (status, _) = await erase;
            if (status == HttpStatusCode.NoContent)
            {
                // The delete committed first: the sale finds no customer and records nothing.
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("customerNotFound", (await ReadJson(response)).GetProperty("code").GetString());
                Assert.Equal(0, await CustomerRows(customer));
                Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
            }
            else
            {
                // The sale committed first: the delete is refused (stale version, or customerHasSales) and the customer stays linked.
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                Assert.Contains(status, new[] { HttpStatusCode.PreconditionFailed, HttpStatusCode.Conflict });
                Assert.Equal(1, await CustomerRows(customer));
                Assert.Equal(1, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
            }

            Assert.Equal(0, await OrphanedLinks());
        }
    }

    [Fact]
    public async Task DeleteRacingASale_WithAFreshVersion_IsRefusedWithCustomerHasSales_OrWinsFirst()
    {
        // The delete re-reads the version under the lock, so run it with the version of the customer as the sale left it: the delete
        // must then refuse with customerHasSales rather than remove a customer with a linked sale.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Lampe"));
        var (customer, _) = await SeedWithCard(_factory, "Race", SaleApi.UniqueName("Kunde"));
        Assert.Equal(HttpStatusCode.Created, (await SellAsync(setup.RegisterId, customer, article)).StatusCode);

        var (status, code) = await EraseAsync(customer, await ETagOf(customer), anonymise: false);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("customerHasSales", code);
        Assert.Equal(1, await CustomerRows(customer));
        Assert.Equal(0, await OrphanedLinks());
    }

    [Fact]
    public async Task TwoParallelAnonymises_ExactlyOneWins_AndTheHistoryHasOneAnonymisedEntry()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var (customer, _) = await SeedWithCard(_factory, "Race", SaleApi.UniqueName("Kunde"));
            await CustomerTestData.SeedSaleForCustomerAsync(_factory, customer);
            var etag = await ETagOf(customer);

            var results = await Task.WhenAll(EraseAsync(customer, etag, anonymise: true), EraseAsync(customer, etag, anonymise: true));

            Assert.Equal(1, results.Count(r => r.Status == HttpStatusCode.OK));
            var loser = results.Single(r => r.Status != HttpStatusCode.OK);
            Assert.Contains(loser.Status, new[] { HttpStatusCode.PreconditionFailed, HttpStatusCode.Conflict });
            if (loser.Status == HttpStatusCode.Conflict)
            {
                Assert.Equal("customerAnonymised", loser.Code);
            }

            Assert.Equal((byte)3, await StatusOf(customer));
            Assert.Equal(
                1,
                await Scalar<int>(
                    _factory,
                    $"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {CustomerType} AND EntityId = @id AND Event = {AnonymisedEvent}",
                    ("@id", customer)));
        }
    }

    [Fact]
    public async Task AnonymiseRacingADelete_OneWins_AndNothingIsOrphaned()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var (customer, _) = await SeedWithCard(_factory, "Race", SaleApi.UniqueName("Kunde"));
            await CustomerTestData.SeedSaleForCustomerAsync(_factory, customer);
            var etag = await ETagOf(customer);

            var results = await Task.WhenAll(EraseAsync(customer, etag, anonymise: true), EraseAsync(customer, etag, anonymise: false));

            // A customer with a sale cannot be deleted, so only the anonymisation can win; the delete is refused whichever comes first.
            Assert.Equal(HttpStatusCode.OK, results[0].Status);
            Assert.Contains(results[1].Status, new[] { HttpStatusCode.PreconditionFailed, HttpStatusCode.Conflict });
            Assert.Equal(1, await CustomerRows(customer));
            Assert.Equal(0, await OrphanedLinks());
        }
    }
}
