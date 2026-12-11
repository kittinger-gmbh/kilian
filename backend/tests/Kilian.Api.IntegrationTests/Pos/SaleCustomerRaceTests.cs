using System.Net;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Races of the customer sale (feature 015, research R6, FR-028): parallel sales to one customer all succeed and <c>LastSaleAt</c> ends at
/// the latest <c>RecordedAt</c>; a sale racing a deactivation or anonymisation is either recorded in full for a customer that was active
/// at commit, or refused with <c>customerInactive</c>, never a sale for a customer deactivated before the commit; two registers selling to
/// one customer and the same articles in opposite order do not deadlock (lock order register, state, customer, articles, location).
/// </summary>
public sealed class SaleCustomerRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleCustomerRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private async Task<HttpResponseMessage> SellAsync(Guid registerId, Guid customer, params Guid[] articles)
    {
        using var client = _api.As(Caller.User);
        var lines = articles.Select(article => CustomerSaleApi.WithCustomerFields(SaleApi.Line(article, 1m, 20.00m), 10m, "customer", true)).ToArray();
        var sale = CustomerSaleApi.WithCustomer(SaleApi.Sale(Guid.CreateVersion7(), lines), customer, 10m);
        return await SaleApi.RecordAsync(client, registerId, sale);
    }

    private Task<Guid> SeedCustomerAsync() =>
        CustomerTestData.SeedCustomerAsync(_factory, "Race", SaleApi.UniqueName("Kunde"), CustomerApi.NextSeededCard());

    [Fact]
    public async Task ParallelSales_ToOneCustomer_FromTwoRegisters_BothSucceed_AndLastSaleAtIsTheLatestRecordedAt()
    {
        var first = await SaleApi.SeedRegisterAsync(_factory);
        var second = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Kerze"));
        var customer = await SeedCustomerAsync();

        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 3).Select(_ => SellAsync(first.RegisterId, customer, article))
                .Concat(Enumerable.Range(0, 3).Select(_ => SellAsync(second.RegisterId, customer, article))));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(6, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));

        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        var later = await Task.WhenAll(SellAsync(first.RegisterId, customer, article), SellAsync(second.RegisterId, customer, article));
        Assert.All(later, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        var latest = await PosTestData.ScalarAsync<DateTimeOffset>(_factory, "SELECT MAX(RecordedAt) FROM RegisterTransactions WHERE CustomerId = @c", ("@c", customer));
        Assert.Equal(latest, await CustomerSaleApi.LastSaleAtAsync(_factory, customer));
        Assert.Equal(8, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaleRacingADeactivationOrAnonymisation_IsRecordedInFull_OrRefused_NeverForAnInactiveCustomer(bool anonymise)
    {
        for (var round = 0; round < 4; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Vase"));
            var customer = await SeedCustomerAsync();

            var sale = SellAsync(setup.RegisterId, customer, article);
            var change = anonymise ? CustomerSaleApi.AnonymiseAsync(_factory, customer) : CustomerSaleApi.SetStatusAsync(_factory, customer, (byte)CustomerStatus.Deactivated);
            await Task.WhenAll(sale, change);

            var response = await sale;
            if (response.StatusCode == HttpStatusCode.Created)
            {
                // The sale took the customer lock first and committed with an active customer: whole sale, link and LastSaleAt.
                Assert.Equal(1, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
                Assert.NotNull(await CustomerSaleApi.LastSaleAtAsync(_factory, customer));
                Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("customerInactive", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
                Assert.Equal(0, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
                Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
                Assert.Null(await CustomerSaleApi.LastSaleAtAsync(_factory, customer));
            }
        }
    }

    [Fact]
    public async Task TwoRegisters_SellingTheSameCustomerAndArticlesInOppositeOrder_DoNotDeadlock()
    {
        var first = await SaleApi.SeedRegisterAsync(_factory);
        var second = await SaleApi.SeedRegisterAsync(_factory);
        var one = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Eins"));
        var two = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Zwei"));
        var customer = await SeedCustomerAsync();

        var tasks = new List<Task<HttpResponseMessage>>();
        for (var i = 0; i < 6; i++)
        {
            tasks.Add(SellAsync(first.RegisterId, customer, one, two));
            tasks.Add(SellAsync(second.RegisterId, customer, two, one));
        }

        var responses = await Task.WhenAll(tasks);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(12, await CustomerSaleApi.LinkedTransactionsAsync(_factory, customer));
    }
}
