using System.Net;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.ProceedsAccounts;

/// <summary>GET /api/proceeds-accounts/{id} as ProceedsAccountDetails (US5; data-model.md API views, FR-031).</summary>
public sealed class ProceedsAccountDetailsTests : IClassFixture<KilianFactory>
{
    private const string AdminName = "Test Person";

    private readonly KilianFactory _factory;
    private readonly CategoryApi _api;

    public ProceedsAccountDetailsTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new CategoryApi(factory);
    }

    [Fact]
    public async Task Get_ReturnsTheAccountWithStampsAndItsCategoriesAsDisplayNames_InTreeOrder()
    {
        using var admin = _api.Admin();
        var createdAt = _factory.Time.GetUtcNow();
        var account = await _api.CreateAccount(admin);
        var other = await _api.CreateAccount(admin);
        var parent = await _api.CreateCategory(admin, other.Id, name: UniqueName("Weihnachten"));
        var sub = await _api.CreateCategory(admin, account.Id, parent.Id, "Kerzen");
        var top = await _api.CreateCategory(admin, account.Id, name: UniqueName("Zubehör"));
        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{top.Id}/active", await ListETag(admin, top.Id), "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var response = await admin.GetAsync($"{AccountsUrl}/{account.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(account.Id, json.GetProperty("id").GetGuid());
        Assert.Equal(2, json.GetProperty("categoryCount").GetInt32());
        Assert.True(json.GetProperty("taxRate").GetProperty("percentage").ValueKind is System.Text.Json.JsonValueKind.Number);
        Assert.Equal(json.GetProperty("etag").GetString(), response.Headers.ETag!.Tag);
        Assert.Equal(createdAt, json.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(AdminName, json.GetProperty("created").GetProperty("by").GetString());
        Assert.Equal(createdAt, json.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());

        var categories = json.GetProperty("categories").EnumerateArray().ToArray();
        Assert.Equal([sub.Id, top.Id], categories.Select(c => c.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal([$"{parent.Name} | Kerzen", top.Name], categories.Select(c => c.GetProperty("displayName").GetString()!).ToArray());
        Assert.Equal([true, false], categories.Select(c => c.GetProperty("isActive").GetBoolean()).ToArray());
    }

    [Fact]
    public async Task Get_ForUser_OmitsBy()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.GetAsync($"{AccountsUrl}/{account.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        foreach (var stamp in new[] { "created", "lastChanged" })
        {
            Assert.False(json.GetProperty(stamp).TryGetProperty("by", out _));
        }

        Assert.DoesNotContain(AdminName, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_WithoutCategories_ReturnsAnEmptyList_AndLastChangedFollowsARename()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        _factory.Time.Advance(TimeSpan.FromMinutes(5));
        var later = _factory.Time.GetUtcNow();
        var rename = await admin.SendAsync(Request(HttpMethod.Put, $"{AccountsUrl}/{account.Id}", account.ETag, $"{{\"name\":\"{UniqueName("Neu")}\"}}"));
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        var json = await ReadJson(await admin.GetAsync($"{AccountsUrl}/{account.Id}"));

        Assert.Empty(json.GetProperty("categories").EnumerateArray());
        Assert.Equal(later, json.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
        Assert.True(json.GetProperty("created").GetProperty("at").GetDateTimeOffset() < later);
    }

    [Fact]
    public async Task Get_UnknownId_Returns404()
    {
        using var admin = _api.Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{AccountsUrl}/{Guid.NewGuid()}")).StatusCode);
    }
}
