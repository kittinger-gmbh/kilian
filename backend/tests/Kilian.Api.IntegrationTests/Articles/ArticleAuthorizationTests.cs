using System.Net;
using System.Net.Http.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// 401/403 matrix for the article operations (research R1, R9). Users may read and create articles; only Admins may delete.
/// Later stories extend this file with their operations.
/// </summary>
public sealed class ArticleAuthorizationTests : IClassFixture<KilianFactory>
{
    private readonly ArticleApi _api;

    public ArticleAuthorizationTests(KilianFactory factory) => _api = new ArticleApi(factory);

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await client.PostAsJsonAsync(Url, Body(seed));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, _) = await _api.CreateArticle(admin, seed);
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{id}");

        Assert.Equal(expected, response.StatusCode);
    }
}
