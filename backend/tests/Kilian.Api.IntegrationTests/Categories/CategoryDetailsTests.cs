using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>GET /api/categories/{id} as CategoryDetails (US5; data-model.md API views, FR-018, FR-031).</summary>
public sealed class CategoryDetailsTests : IClassFixture<KilianFactory>
{
    private const string AdminName = "Test Person";

    private readonly KilianFactory _factory;
    private readonly CategoryApi _api;

    public CategoryDetailsTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new CategoryApi(factory);
    }

    [Fact]
    public async Task Get_Parent_ReturnsNullParentAndItsSubcategoriesByName()
    {
        using var admin = _api.Admin();
        var createdAt = _factory.Time.GetUtcNow();
        var account = await _api.CreateAccount(admin);
        var parent = await _api.CreateCategory(admin, account.Id, name: UniqueName("Weihnachten"));
        var balls = await _api.CreateCategory(admin, account.Id, parent.Id, "Kugeln");
        var candles = await _api.CreateCategory(admin, account.Id, parent.Id, "Kerzen");
        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{balls.Id}/active", await ListETag(admin, balls.Id), "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var response = await admin.GetAsync($"{Url}/{parent.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(parent.Id, json.GetProperty("id").GetGuid());
        Assert.Equal(parent.Name, json.GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("parent").ValueKind);
        Assert.Equal(2, json.GetProperty("subcategoryCount").GetInt32());
        Assert.False(json.GetProperty("isLeaf").GetBoolean());
        Assert.Equal(json.GetProperty("etag").GetString(), response.Headers.ETag!.Tag);
        Assert.Equal(createdAt, json.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(AdminName, json.GetProperty("created").GetProperty("by").GetString());
        Assert.Equal(account.Id, json.GetProperty("proceedsAccount").GetProperty("id").GetGuid());

        var subs = json.GetProperty("subcategories").EnumerateArray().ToArray();
        Assert.Equal([candles.Id, balls.Id], subs.Select(s => s.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal([$"{parent.Name} | Kerzen", $"{parent.Name} | Kugeln"], subs.Select(s => s.GetProperty("displayName").GetString()!).ToArray());
        Assert.Equal([true, false], subs.Select(s => s.GetProperty("isActive").GetBoolean()).ToArray());
    }

    [Fact]
    public async Task Get_Subcategory_ReturnsItsParentAsRef_AndNoSubcategories()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var parent = await _api.CreateCategory(admin, account.Id, name: UniqueName("Weihnachten"));
        var sub = await _api.CreateCategory(admin, account.Id, parent.Id, "Kerzen");
        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{parent.Id}/active", await ListETag(admin, parent.Id), "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var json = await ReadJson(await admin.GetAsync($"{Url}/{sub.Id}"));

        Assert.Equal($"{parent.Name} | Kerzen", json.GetProperty("displayName").GetString());
        Assert.True(json.GetProperty("isLeaf").GetBoolean());
        var parentRef = json.GetProperty("parent");
        Assert.Equal(parent.Id, parentRef.GetProperty("id").GetGuid());
        Assert.Equal(parent.Name, parentRef.GetProperty("displayName").GetString());
        Assert.False(parentRef.GetProperty("isActive").GetBoolean());
        Assert.Empty(json.GetProperty("subcategories").EnumerateArray());
        // The cascade wrote the entry for the subcategory after its creation.
        Assert.Equal(_factory.Time.GetUtcNow(), json.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public async Task Get_AfterRenamingTheParent_TheDisplayNameReflectsItImmediately()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var parent = await _api.CreateCategory(admin, account.Id, name: UniqueName("Alt"));
        var sub = await _api.CreateCategory(admin, account.Id, parent.Id, "Kerzen");
        var newName = UniqueName("Neu");
        var rename = await Put(admin, parent.Id, newName, account.Id, await ListETag(admin, parent.Id));
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        var json = await ReadJson(await admin.GetAsync($"{Url}/{sub.Id}"));

        Assert.Equal($"{newName} | Kerzen", json.GetProperty("displayName").GetString());
        Assert.Equal(newName, json.GetProperty("parent").GetProperty("displayName").GetString());
        var parentJson = await ReadJson(await admin.GetAsync($"{Url}/{parent.Id}"));
        Assert.Equal($"{newName} | Kerzen", parentJson.GetProperty("subcategories")[0].GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Get_ForUser_OmitsBy()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var category = await _api.CreateCategory(admin, account.Id);
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.GetAsync($"{Url}/{category.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        foreach (var stamp in new[] { "created", "lastChanged" })
        {
            Assert.True(json.GetProperty(stamp).TryGetProperty("at", out _));
            Assert.False(json.GetProperty(stamp).TryGetProperty("by", out _));
        }

        Assert.DoesNotContain(AdminName, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_UnknownId_Returns404()
    {
        using var admin = _api.Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }
}
