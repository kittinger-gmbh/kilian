using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Races of the cancellation (FR-030a to FR-030d, research R4/R6): a double cancel gives one 201 and one 409 <c>alreadyCancelled</c> and changes
/// balance and stock once; a cancel racing a deactivation of the location is recorded in full or refused with <c>locationInactive</c>, no
/// deadlock; a cancel racing sales of the same register keeps the numbers gap-free. Written before <c>SaleRecorder</c> cancels (T126): the
/// cancel endpoint answers 404 now, so every case is red.
/// </summary>
public sealed class CancelRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CancelRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private sealed record Sold(SaleApi.PosSetup Setup, Guid Article, Guid SaleId);

    private async Task<Sold> SellAsync()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SeedStockAsync(_factory, article, setup.LocationId, 5m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(article, 2m, 5.00m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new Sold(setup, article, id);
    }

    private async Task<HttpResponseMessage> CancelAsync(Sold sold)
    {
        using var client = _api.As(Caller.User);
        return await client.PostAsync(
            $"/api/pos/registers/{sold.Setup.RegisterId}/transactions/{sold.SaleId}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));
    }

    [Fact]
    public async Task ParallelDoubleCancel_GivesOneCreated_AndOneAlreadyCancelled_ChangingBalanceAndStockOnce()
    {
        var sold = await SellAsync();

        var responses = await Task.WhenAll(CancelAsync(sold), CancelAsync(sold));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        var refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("alreadyCancelled", (await ArticleApi.ReadJson(refused)).GetProperty("code").GetString());
        Assert.Equal((0m, 2, 0m), await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal(5m, await PosTestData.StockOfAsync(_factory, sold.Article, sold.Setup.LocationId));
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM RegisterTransactions WHERE CancelsTransactionId = @s", ("@s", sold.SaleId)));
    }

    [Fact]
    public async Task CancelRacingALocationDeactivation_IsRecordedInFull_OrRefused_WithoutDeadlock()
    {
        for (var round = 0; round < 4; round++)
        {
            var sold = await SellAsync();

            var cancel = CancelAsync(sold);
            var deactivate = PosTestData.ExecuteAsync(_factory, "UPDATE StockLocations SET IsActive = 0 WHERE Id = @l", ("@l", sold.Setup.LocationId));
            var response = await cancel;
            await deactivate;

            var stock = await PosTestData.StockOfAsync(_factory, sold.Article, sold.Setup.LocationId);
            var state = await PosTestData.StateAsync(_factory, sold.Setup.RegisterId);
            if (response.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal((5m, (0m, 2, 0m)), (stock, state));
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal("locationInactive", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
                Assert.Equal((3m, (10.00m, 1, 10.00m)), (stock, state));
            }
        }
    }

    [Fact]
    public async Task CancelRacingSales_OfTheSameRegister_KeepsTheNumbersGapFree()
    {
        var sold = await SellAsync();
        var other = await SaleApi.SeedArticleAsync(_factory, 20m);

        var sales = Enumerable.Range(0, 5).Select(async _ =>
        {
            using var client = _api.As(Caller.User);
            return await SaleApi.RecordAsync(client, sold.Setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(other, 1m, 1.00m)));
        });
        var responses = await Task.WhenAll(sales.Append(CancelAsync(sold)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal((5.00m, 7, 5.00m), await PosTestData.StateAsync(_factory, sold.Setup.RegisterId));
        Assert.Equal(7, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(DISTINCT Number) FROM RegisterTransactions WHERE RegisterId = @r AND Number BETWEEN 1 AND 7", ("@r", sold.Setup.RegisterId)));
    }
}
