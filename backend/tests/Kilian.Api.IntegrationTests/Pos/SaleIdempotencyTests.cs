using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// A repeated finalize is idempotent by the client's transaction id (FR-029, research R6): the same id again answers 200 with the stored
/// sale and records nothing a second time; an id used on another register is 409 <c>idConflict</c>; parallel requests with one id produce
/// exactly one 201 and one number. Written before <c>SaleRecorder</c> exists (T064): every case is red.
/// </summary>
public sealed class SaleIdempotencyTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public SaleIdempotencyTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    [Fact]
    public async Task SameId_Again_Returns200_WithTheSameNumber_AndRecordsNothingTwice()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SeedStockAsync(_factory, candle, setup.LocationId, 5m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var body = SaleApi.Sale(id, SaleApi.Line(candle, 2m, 4.50m));

        var first = await SaleApi.RecordAsync(client, setup.RegisterId, body);
        var repeat = await SaleApi.RecordAsync(client, setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var firstJson = await ArticleApi.ReadJson(first);
        var repeatJson = await ArticleApi.ReadJson(repeat);
        Assert.Equal(1, repeatJson.GetProperty("number").GetInt32());
        Assert.Equal(firstJson.GetProperty("id").GetGuid(), repeatJson.GetProperty("id").GetGuid());
        Assert.Equal(firstJson.GetProperty("total").GetDecimal(), repeatJson.GetProperty("total").GetDecimal());
        Assert.Equal(firstJson.GetProperty("stockMovementId").GetGuid(), repeatJson.GetProperty("stockMovementId").GetGuid());

        Assert.Equal((9.00m, 1, 9.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
        Assert.Equal(3m, await PosTestData.StockOfAsync(_factory, candle, setup.LocationId));
    }

    [Fact]
    public async Task SameId_Again_AfterTheRegisterWasDeactivated_StillReturns200()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var body = SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m));
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, body)).StatusCode);
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, false);

        var repeat = await SaleApi.RecordAsync(client, setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
    }

    [Fact]
    public async Task SameId_OnAnotherRegister_IsRefused_WithIdConflict()
    {
        var first = await SaleApi.SeedRegisterAsync(_factory);
        var second = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var body = SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m));
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, first.RegisterId, body)).StatusCode);

        var response = await SaleApi.RecordAsync(client, second.RegisterId, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("idConflict", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, second.RegisterId));
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, second.RegisterId));
    }

    [Fact]
    public async Task ParallelRequests_WithOneId_RecordOneSale_OneCreated_TheRestOk()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        var body = SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var client = _api.As(Caller.User);
            return await SaleApi.RecordAsync(client, setup.RegisterId, body);
        }));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        foreach (var response in responses)
        {
            Assert.Equal(1, (await ArticleApi.ReadJson(response)).GetProperty("number").GetInt32());
        }

        Assert.Equal((4.50m, 1, 4.50m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
    }
}
