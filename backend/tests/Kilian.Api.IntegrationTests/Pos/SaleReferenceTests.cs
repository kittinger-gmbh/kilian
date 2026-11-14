using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// A recorded sale keeps what it refers to (FR-034, FR-030c, FR-030f, research R8): deleting an article, tax rate or account that a sale line
/// refers to is refused with <c>inUse</c> (an article: <c>hasStockMovements</c>, as a finalized movement refers to it); the sale movement appears in the movement list with its type and a link to the transaction; a
/// sale movement cannot be reverted (<c>notRevertable</c>); its <c>EffectiveAt</c> is the time of the recording, so the inventory (007)
/// counts it like any other movement. Written before the sale endpoints and the guards exist (T065–T067): all cases are red.
/// </summary>
public sealed class SaleReferenceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;
    private readonly StockApi _stock;

    public SaleReferenceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
        _stock = new StockApi(factory);
    }

    /// <summary>Records one candle sale and returns the transaction id and the number, after seeding stock for the movement.</summary>
    private async Task<(SaleApi.PosSetup Setup, Guid Candle, Guid TransactionId)> RecordSaleAsync()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SeedStockAsync(_factory, candle, setup.LocationId, 3m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (setup, candle, id);
    }

    /// <summary>The DELETE of an item as Admin, with the current ETag read from its URL.</summary>
    private async Task<HttpResponseMessage> DeleteAsync(string url)
    {
        using var admin = _api.As(Caller.Admin);
        var current = await admin.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        return await admin.SendAsync(ArticleApi.Request(HttpMethod.Delete, url, current.Headers.ETag!.Tag));
    }

    [Fact]
    public async Task DeleteArticle_ReferencedBySale_IsRefused_WithHasStockMovements()
    {
        var (_, candle, _) = await RecordSaleAsync();

        var response = await DeleteAsync($"/api/articles/{candle}");

        // Contract 004/005 (ArticleRefusal): a finalized movement refers to the article; the sale movement is one of them.
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("hasStockMovements", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task DeleteTaxRate_ReferencedBySale_IsRefused_WithInUse()
    {
        await RecordSaleAsync();
        var taxRate = await SaleApi.TaxRateIdAsync(_factory, 20m);

        var response = await DeleteAsync($"/api/tax-rates/{taxRate}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("inUse", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task DeleteProceedsAccount_ReferencedBySale_IsRefused_WithInUse()
    {
        var (_, candle, _) = await RecordSaleAsync();
        var account = await PosTestData.ProceedsAccountOfArticleAsync(_factory, candle);

        var response = await DeleteAsync($"/api/proceeds-accounts/{account}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("inUse", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task SaleMovement_IsListedAsSale_WithTheLinkToTheTransaction()
    {
        var (setup, _, transactionId) = await RecordSaleAsync();
        var movementId = (await PosTestData.TransactionAsync(_factory, transactionId)).StockMovementId;
        using var admin = _api.As(Caller.Admin);

        var response = await admin.GetAsync("/api/stock-movements?status=finalized&type=sale");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ArticleApi.ReadJson(response)).GetProperty("finalized").GetProperty("items").EnumerateArray().ToList();
        Assert.All(items, item => Assert.Equal("sale", item.GetProperty("type").GetString()));
        var item = Assert.Single(items, i => i.GetProperty("id").GetGuid() == movementId);
        var link = item.GetProperty("registerTransaction");
        Assert.Equal(setup.RegisterId, link.GetProperty("registerId").GetGuid());
        Assert.Equal(1, link.GetProperty("number").GetInt32());
        Assert.Equal(transactionId, link.GetProperty("transactionId").GetGuid());
    }

    [Fact]
    public async Task RevertSaleMovement_IsRefused_WithNotRevertable()
    {
        var (_, _, transactionId) = await RecordSaleAsync();
        var movementId = (await PosTestData.TransactionAsync(_factory, transactionId)).StockMovementId!.Value;
        using var admin = _api.As(Caller.Admin);

        var response = await admin.PostAsync($"/api/stock-movements/{movementId}/revert", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notRevertable", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal("finalized", await _stock.StatusOf(movementId));
    }

    [Fact]
    public async Task SaleMovement_EffectiveAt_IsTheTimeOfTheRecording()
    {
        var (_, _, transactionId) = await RecordSaleAsync();
        var transaction = await PosTestData.TransactionAsync(_factory, transactionId);
        var movement = await PosTestData.MovementAsync(_factory, transaction.StockMovementId!.Value);

        Assert.Equal<DateTimeOffset?>(
            await PosTestData.ScalarAsync<DateTimeOffset>(_factory, "SELECT RecordedAt FROM RegisterTransactions WHERE Id = @t", ("@t", transactionId)),
            movement.EffectiveAt);
    }
}
