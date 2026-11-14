using System.Net;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Permissions of the sale operations (research R1, contract header): <c>recordSale</c> needs <c>pos.sell</c>; reading a transaction needs
/// <c>pos.sell</c> and <c>registers.view</c>. No token → 401, a caller without the permissions → 403. Both roles hold both permissions.
/// Written before <c>SaleEndpoints</c> exists (T065): the operations answer 404 now, so the allowed cases are red.
/// </summary>
public sealed class PosAuthorizationTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public PosAuthorizationTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task RecordSale_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(caller);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 4.50m)));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task GetTransaction_ByCaller_NeedsPosSellAndRegistersView(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var id = Guid.CreateVersion7();
        using (var admin = _api.As(Caller.Admin))
        {
            var recorded = await SaleApi.RecordAsync(admin, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(candle, 1m, 4.50m)));
            Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        }

        using var client = _api.As(caller);
        var response = await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, id));

        Assert.Equal(expected, response.StatusCode);
    }
}
