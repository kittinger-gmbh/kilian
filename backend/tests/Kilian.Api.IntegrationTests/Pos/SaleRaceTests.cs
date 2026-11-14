using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Races of the sale finalize (FR-031, research R3, R6): parallel sales on one register get the numbers 1..n without gaps or duplicates
/// and an exact balance; sales of one article from two registers both succeed; a sale racing a deactivation of its article is either
/// recorded in full or refused, never half; sales and edits of the article and location rows do not deadlock (lock order register,
/// state, articles, locations). Written before <c>SaleRecorder</c> exists (T064): every case is red.
/// </summary>
public sealed class SaleRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private async Task<HttpResponseMessage> SellAsync(Guid registerId, Guid article, decimal count = 1m, decimal price = 2.00m)
    {
        using var client = _api.As(Caller.User);
        return await SaleApi.RecordAsync(client, registerId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(article, count, price)));
    }

    [Fact]
    public async Task TenParallelSales_GetTheNumbersOneToTen_AndTheExactBalance()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);

        var responses = await Task.WhenAll(Enumerable.Range(1, 10).Select(i => SellAsync(setup.RegisterId, candle, count: 1m, price: i)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var numbers = new List<int>();
        foreach (var response in responses)
        {
            numbers.Add((await ArticleApi.ReadJson(response)).GetProperty("number").GetInt32());
        }

        Assert.Equal(Enumerable.Range(1, 10), numbers.Order());
        Assert.Equal((55.00m, 10, 55.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(10, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(10, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(DISTINCT Number) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(-10m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
        // The balance after each transaction follows its number: the running sum of the amounts in number order.
        var balances = await PosTestData.ScalarAsync<int>(
            _factory,
            "SELECT COUNT(*) FROM RegisterTransactions t WHERE t.RegisterId = @r AND t.BalanceAfter = " +
            "(SELECT SUM(x.Amount) FROM RegisterTransactions x WHERE x.RegisterId = t.RegisterId AND x.Number <= t.Number)",
            ("@r", setup.RegisterId));
        Assert.Equal(10, balances);
    }

    [Fact]
    public async Task ParallelSales_OfOneArticle_FromTwoRegisters_BothSucceed_AndTheStockIsBeforeMinusBoth()
    {
        var firstSetup = await SaleApi.SeedRegisterAsync(_factory);
        var secondSetup = await SaleApi.SeedRegisterAsync(_factory);
        var location = firstSetup.LocationId;
        var first = firstSetup.RegisterId;
        var second = secondSetup.RegisterId;
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET LocationId = @l WHERE Id = @r", ("@l", location), ("@r", second));
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SeedStockAsync(_factory, candle, location, 10m);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 3).Select(_ => SellAsync(first, candle, count: 2m))
                .Concat(Enumerable.Range(0, 3).Select(_ => SellAsync(second, candle, count: 1m))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(10m - 6m - 3m, await PosTestData.StockOfAsync(_factory, candle, location));
        Assert.Equal((12.00m, 3, 12.00m), await PosTestData.StateAsync(_factory, first));
        Assert.Equal((6.00m, 3, 6.00m), await PosTestData.StateAsync(_factory, second));
    }

    [Fact]
    public async Task SaleRacingADeactivation_IsRecordedInFull_OrRefused_NeverInconsistent()
    {
        for (var round = 0; round < 4; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var candle = await SaleApi.SeedArticleAsync(_factory, 20m);

            var sale = SellAsync(setup.RegisterId, candle);
            var deactivate = PosTestData.SetArticleActiveAsync(_factory, candle, false);
            var response = await sale;
            await deactivate;

            var transactions = await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId);
            var movements = await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId);
            var stock = await PosTestData.StockOfAsync(_factory, candle, setup.LocationId);
            var state = await PosTestData.StateAsync(_factory, setup.RegisterId);
            if (response.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal((1, 1, -1m), (transactions, movements, stock));
                Assert.Equal((2.00m, 1, 2.00m), state);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("articleInactive", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
                Assert.Equal((0, 0, 0m), (transactions, movements, stock));
                Assert.Equal((0m, 0, 0m), state);
            }
        }
    }

    [Fact]
    public async Task SalesRacingEditsOfTheArticleAndTheLocation_DoNotDeadlock_AndAllSucceed()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);

        var sales = Enumerable.Range(0, 6).Select(i => SellAsync(setup.RegisterId, i % 2 == 0 ? candle : book)).ToList();
        var edits = Enumerable.Range(0, 6).Select(async i =>
        {
            await PosTestData.RenameArticleAsync(_factory, candle, $"Kerze {i}");
            await PosTestData.ExecuteAsync(_factory, "UPDATE StockLocations SET Name = @n WHERE Id = @l", ("@n", SaleApi.UniqueName("Lager")), ("@l", setup.LocationId));
            await PosTestData.RenameArticleAsync(_factory, book, $"Buch {i}");
        }).ToList();

        var responses = await Task.WhenAll(sales);
        await Task.WhenAll(edits);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal((12.00m, 6, 12.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }
}
