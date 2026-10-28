using System.Net;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>
/// 401/403 matrix for the category operations (research R9). Users may only read the list and one category.
/// </summary>
public sealed class CategoryAuthorizationTests : IClassFixture<KilianFactory>
{
    private readonly CategoryApi _api;

    public CategoryAuthorizationTests(KilianFactory factory) => _api = new CategoryApi(factory);

    private async Task<(Guid AccountId, Guid Id, string ETag)> Seed()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var category = await _api.CreateCategory(admin, account.Id);
        return (account.Id, category.Id, category.ETag);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_ByCaller(Caller caller, HttpStatusCode expected)
    {
        await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await client.GetAsync(Url);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            var first = (await ReadJson(response)).EnumerateArray().First();
            Assert.False(string.IsNullOrEmpty(first.GetProperty("displayName").GetString()));
        }
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (_, id, _) = await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{id}");

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            Assert.False(string.IsNullOrEmpty((await ReadJson(response)).GetProperty("displayName").GetString()));
        }
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (accountId, _, _) = await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await Post(client, UniqueName(), accountId);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Update_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (accountId, id, etag) = await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await Put(client, id, UniqueName("Neu"), accountId, etag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task SetActive_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (_, id, etag) = await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", etag, "{\"isActive\":false}"));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.NoContent)]
    public async Task Delete_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (_, id, etag) = await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        var response = await Delete(client, id, etag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task History_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var (_, id, _) = await Seed();
        using var client = _api.Factory.CreateClientAs(caller);

        Assert.Equal(expected, (await client.GetAsync($"{Url}/{id}/history")).StatusCode);
    }
}
