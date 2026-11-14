using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Races of the day closing (FR-037, research R3, R5): a closing racing a sale either sees the sale (<c>lastNumberChanged</c>) or comes
/// first and the sale answers <c>dayClosed</c>, never both succeed; the balance never disagrees with the closing's <c>Expected</c>; two
/// parallel closings give one 201 and one 409; two parallel reopenings give one 200 and one 409. Written before
/// <c>DayClosingEndpoints</c> exists (T096): every case is red.
/// </summary>
public sealed class DayClosingRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public DayClosingRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static string ClosingsUrl(Guid registerId) => $"/api/pos/registers/{registerId}/closings";

    private async Task<HttpResponseMessage> CloseAsync(Guid registerId, decimal counted, int expectedLastNumber)
    {
        using var client = _api.As(Caller.User);
        return await client.PostAsync(
            ClosingsUrl(registerId),
            SaleApi.Content(new JsonObject
            {
                ["counted"] = JsonValue.Create(counted),
                ["expectedLastNumber"] = JsonValue.Create(expectedLastNumber),
            }));
    }

    private async Task<HttpResponseMessage> ReopenAsync(Guid registerId, Guid closingId)
    {
        using var client = _api.As(Caller.User);
        return await client.PostAsync($"{ClosingsUrl(registerId)}/{closingId}/reopen", null);
    }

    private async Task<HttpResponseMessage> SellAsync(Guid registerId, Guid article, decimal price)
    {
        using var client = _api.As(Caller.User);
        return await SaleApi.RecordAsync(client, registerId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(article, 1m, price)));
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Conflict
            ? (await ArticleApi.ReadJson(response)).GetProperty("code").GetString()
            : null;

    [Fact]
    public async Task CloseRacingASale_ExactlyOneWins_AndTheBalanceMatchesTheClosing()
    {
        for (var round = 0; round < 6; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
            Assert.Equal(HttpStatusCode.Created, (await SellAsync(setup.RegisterId, candle, 9.90m)).StatusCode);

            var close = CloseAsync(setup.RegisterId, 9.90m, 1);
            var sale = SellAsync(setup.RegisterId, candle, 4.50m);
            var closeResponse = await close;
            var saleResponse = await sale;

            var state = await PosTestData.StateAsync(_factory, setup.RegisterId);
            var closings = await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId));
            if (closeResponse.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal("dayClosed", await CodeAsync(saleResponse));
                Assert.Equal(1, closings);
                Assert.Equal(9.90m, state.Balance);
                Assert.Equal(1, state.LastNumber);
            }
            else
            {
                Assert.Equal("lastNumberChanged", await CodeAsync(closeResponse));
                Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
                Assert.Equal(0, closings);
                Assert.Equal(14.40m, state.Balance);
            }

            if (closings == 1)
            {
                var expected = await PosTestData.ScalarAsync<decimal>(
                    _factory, "SELECT Expected FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId));
                Assert.Equal(state.Balance, expected);
                Assert.Equal(state.LastNumber, await PosTestData.ScalarAsync<int>(
                    _factory, "SELECT LastNumber FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId)));
            }
        }
    }

    [Fact]
    public async Task TwoParallelClosings_OneIsCreated_TheOtherIsRefused()
    {
        for (var round = 0; round < 3; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
            Assert.Equal(HttpStatusCode.Created, (await SellAsync(setup.RegisterId, candle, 9.90m)).StatusCode);

            var responses = await Task.WhenAll(CloseAsync(setup.RegisterId, 9.90m, 1), CloseAsync(setup.RegisterId, 9.90m, 1));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var refused = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("noOpenDay", await CodeAsync(refused));
            Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        }
    }

    [Fact]
    public async Task TwoParallelReopenings_OneSucceeds_TheOtherIsRefused()
    {
        for (var round = 0; round < 3; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
            Assert.Equal(HttpStatusCode.Created, (await SellAsync(setup.RegisterId, candle, 9.90m)).StatusCode);
            var closing = await ArticleApi.ReadJson(await CloseAsync(setup.RegisterId, 9.90m, 1));
            var closingId = closing.GetProperty("id").GetGuid();

            var responses = await Task.WhenAll(ReopenAsync(setup.RegisterId, closingId), ReopenAsync(setup.RegisterId, closingId));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            var refused = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("notReopenable", await CodeAsync(refused));
            Assert.Equal(1, await PosTestData.ScalarAsync<int>(
                _factory, "SELECT COUNT(*) FROM RegisterStates WHERE RegisterId = @r AND OpenDayId IS NOT NULL", ("@r", setup.RegisterId)));
        }
    }
}
