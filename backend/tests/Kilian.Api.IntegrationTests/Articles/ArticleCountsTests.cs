using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// <c>activeArticleCount</c> of vendors and categories (US6; FR-035 – FR-037, research R9): the list and the read carry the number of
/// active articles. A parent category counts the articles of its subcategories.
/// </summary>
public sealed class ArticleCountsTests : IClassFixture<KilianFactory>
{
    private const string VendorsUrl = "/api/vendors";

    private readonly ArticleApi _api;
    private readonly CategoryApi _categories;

    public ArticleCountsTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        _categories = new CategoryApi(factory);
    }

    private static async Task<JsonElement> VendorInList(HttpClient client, Guid id) =>
        (await ReadJson(await client.GetAsync(VendorsUrl))).EnumerateArray().Single(v => v.GetProperty("id").GetGuid() == id);

    private static async Task<JsonElement> VendorRead(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{VendorsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    /// <summary>Sets an article inactive and returns the ETag of the changed article.</summary>
    private static async Task<string> Deactivate(HttpClient client, Guid id, string etag)
    {
        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", etag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private static async Task<string> Activate(HttpClient client, Guid id, string etag)
    {
        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", etag, "{\"isActive\":true}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    [Fact]
    public async Task Vendor_ListAndRead_CountOnlyActiveArticles_TwelveActiveAndThreeInactive_ReturnTwelve()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var articles = new List<(Guid Id, string ETag)>();
        for (var i = 0; i < 15; i++)
        {
            articles.Add(await _api.CreateArticle(admin, seed));
        }

        foreach (var (id, etag) in articles.TakeLast(3))
        {
            await Deactivate(admin, id, etag);
        }

        Assert.Equal(12, (await VendorInList(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());
        Assert.Equal(12, (await VendorRead(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());
    }

    [Fact]
    public async Task Vendor_WithoutArticles_CountsZero()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);

        Assert.Equal(0, (await VendorInList(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());
        Assert.Equal(0, (await VendorRead(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());
    }

    [Fact]
    public async Task Vendor_DeactivatingAnArticleLowersTheCount_AndReactivatingRaisesIt()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed);
        Assert.Equal(1, (await VendorRead(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());

        var off = await Deactivate(admin, article.Id, article.ETag);
        Assert.Equal(0, (await VendorInList(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());
        Assert.Equal(0, (await VendorRead(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());

        await Activate(admin, article.Id, off);
        Assert.Equal(1, (await VendorInList(admin, seed.VendorId)).GetProperty("activeArticleCount").GetInt32());
    }

    [Fact]
    public async Task Category_ListAndRead_CountTheActiveArticlesOfTheLeaf_AndTheParentSumsItsSubcategories()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin); // seed.CategoryId is the first leaf beneath seed.ParentId
        var second = await _categories.CreateCategory(admin, seed.AccountId, seed.ParentId);
        var secondSeed = seed with { CategoryId = second.Id };

        // First leaf: one active, one inactive article. Second leaf: two active articles.
        await _api.CreateArticle(admin, seed);
        var inactive = await _api.CreateArticle(admin, seed);
        await Deactivate(admin, inactive.Id, inactive.ETag);
        await _api.CreateArticle(admin, secondSeed);
        await _api.CreateArticle(admin, secondSeed);

        var firstItem = await CategoryApi.ListItem(admin, seed.CategoryId);
        var secondItem = await CategoryApi.ListItem(admin, second.Id);
        var parentItem = await CategoryApi.ListItem(admin, seed.ParentId);
        Assert.Equal(1, firstItem.GetProperty("activeArticleCount").GetInt32());
        Assert.Equal(2, secondItem.GetProperty("activeArticleCount").GetInt32());
        Assert.Equal(3, parentItem.GetProperty("activeArticleCount").GetInt32());

        Assert.Equal(1, (await ReadJson(await admin.GetAsync($"{CategoryApi.Url}/{seed.CategoryId}"))).GetProperty("activeArticleCount").GetInt32());
        Assert.Equal(3, (await ReadJson(await admin.GetAsync($"{CategoryApi.Url}/{seed.ParentId}"))).GetProperty("activeArticleCount").GetInt32());
    }
}
