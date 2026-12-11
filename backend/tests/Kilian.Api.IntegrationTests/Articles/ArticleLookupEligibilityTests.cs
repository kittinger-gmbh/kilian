using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// <c>customerDiscountEligible</c> of the till lookup (feature 015, FR-027a, research R11): an article is not eligible for the customer
/// discount when its category or its parent category is marked "Kein Kundenrabatt". Articles always have a category (the model requires
/// one), so the "article without category" case of R11 cannot occur.
/// </summary>
public sealed class ArticleLookupEligibilityTests : IClassFixture<KilianFactory>
{
    private const string LookupUrl = "/api/articles/lookup";

    private readonly KilianFactory _factory;
    private readonly CategoryApi _categories;
    private readonly ArticleApi _articles;

    public ArticleLookupEligibilityTests(KilianFactory factory)
    {
        _factory = factory;
        _categories = new CategoryApi(factory);
        _articles = new ArticleApi(factory);
    }

    /// <summary>A vendor, an account, a parent category and a leaf beneath it, all unmarked.</summary>
    private async Task<(ArticleApi.Seed Seed, CategoryApi.Cat Parent, CategoryApi.Cat Leaf)> SeedTree(HttpClient admin)
    {
        var vendor = await admin.PostAsJsonAsync("/api/vendors", new { name = ArticleApi.UniqueName("Lieferant"), calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, vendor.StatusCode);
        var vendorId = (await ArticleApi.ReadJson(vendor)).GetProperty("id").GetGuid();
        var account = await _categories.CreateAccount(admin);
        var parent = await _categories.CreateCategory(admin, account.Id);
        var leaf = await _categories.CreateCategory(admin, account.Id, parent.Id);
        return (new ArticleApi.Seed(vendorId, string.Empty, account.Id, parent.Id, leaf.Id, leaf.ETag), parent, leaf);
    }

    /// <summary>Sets the flag of a category as Admin; <paramref name="flag"/> false clears it.</summary>
    private async Task SetFlag(HttpClient admin, CategoryApi.Cat category, bool flag)
    {
        var read = await admin.GetAsync($"{CategoryApi.Url}/{category.Id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var details = await CategoryApi.ReadJson(read);
        var etag = read.Headers.ETag!.Tag;
        var body = JsonSerializer.Serialize(new
        {
            name = details.GetProperty("name").GetString(),
            proceedsAccountId = details.GetProperty("proceedsAccount").GetProperty("id").GetGuid(),
            noCustomerDiscount = flag,
        });
        var response = await admin.SendAsync(CategoryApi.Request(HttpMethod.Put, $"{CategoryApi.Url}/{category.Id}", etag, body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<JsonElement> TextLookup(HttpClient client, string name)
    {
        var response = await client.GetAsync($"{LookupUrl}?input={Uri.EscapeDataString(name)}&mode=text");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await CategoryApi.ReadJson(response);
    }

    private static bool EligibleInTextResult(JsonElement result, Guid articleId) =>
        result.GetProperty("matches").EnumerateArray()
            .Single(match => match.GetProperty("id").GetGuid() == articleId)
            .GetProperty("customerDiscountEligible").GetBoolean();

    [Fact]
    public async Task Article_InUnmarkedCategoryTree_IsEligible()
    {
        using var admin = _articles.Admin();
        var (seed, _, _) = await SeedTree(admin);
        var name = ArticleApi.UniqueName("Eligible");
        var (articleId, _) = await _articles.CreateArticle(admin, seed, name);

        var result = await TextLookup(admin, name);

        Assert.True(EligibleInTextResult(result, articleId));
    }

    [Fact]
    public async Task Article_InMarkedCategory_IsNotEligible_AndEligibleAgainWhenUnmarked()
    {
        using var admin = _articles.Admin();
        var (seed, _, leaf) = await SeedTree(admin);
        var name = ArticleApi.UniqueName("Markiert");
        var (articleId, _) = await _articles.CreateArticle(admin, seed, name);

        await SetFlag(admin, leaf, true);
        Assert.False(EligibleInTextResult(await TextLookup(admin, name), articleId));

        await SetFlag(admin, leaf, false);
        Assert.True(EligibleInTextResult(await TextLookup(admin, name), articleId));
    }

    [Fact]
    public async Task Article_InSubcategoryOfMarkedParent_IsNotEligible()
    {
        using var admin = _articles.Admin();
        var (seed, parent, _) = await SeedTree(admin);
        var name = ArticleApi.UniqueName("Unterkategorie");
        var (articleId, _) = await _articles.CreateArticle(admin, seed, name);

        await SetFlag(admin, parent, true);

        Assert.False(EligibleInTextResult(await TextLookup(admin, name), articleId));
    }

    [Fact]
    public async Task Article_InSiblingSubcategory_StaysEligible_WhenAnotherLeafIsMarked()
    {
        using var admin = _articles.Admin();
        var (seed, parent, leaf) = await SeedTree(admin);
        var sibling = await _categories.CreateCategory(admin, seed.AccountId, parent.Id);
        var markedName = ArticleApi.UniqueName("Gesperrt");
        var openName = ArticleApi.UniqueName("Offen");
        var (markedId, _) = await _articles.CreateArticle(admin, seed, markedName);
        var (openId, _) = await _articles.CreateArticle(admin, seed with { CategoryId = sibling.Id, CategoryETag = sibling.ETag }, openName);

        await SetFlag(admin, leaf, true);

        Assert.False(EligibleInTextResult(await TextLookup(admin, markedName), markedId));
        Assert.True(EligibleInTextResult(await TextLookup(admin, openName), openId));
    }

    [Fact]
    public async Task Article_FoundByEan_ReportsIneligibility_OfItsMarkedCategory()
    {
        using var admin = _articles.Admin();
        var (seed, _, leaf) = await SeedTree(admin);
        var ean = ArticleApi.NewEan();
        var created = await admin.PostAsJsonAsync(ArticleApi.Url, ArticleApi.Body(seed, null, new JsonObject { ["eans"] = new JsonArray(JsonValue.Create(ean)) }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        await SetFlag(admin, leaf, true);

        var response = await admin.GetAsync($"{LookupUrl}?input={ean}&mode=auto");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var match = (await CategoryApi.ReadJson(response)).GetProperty("match");
        Assert.False(match.GetProperty("customerDiscountEligible").GetBoolean());
    }
}
