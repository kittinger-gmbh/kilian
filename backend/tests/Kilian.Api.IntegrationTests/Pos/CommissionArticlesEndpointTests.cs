using System.Net;
using System.Text.Json;
using Kilian.Api.Categories;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// <c>GET /api/pos/commission-articles</c> (feature 017, T040; FR-021 to FR-023, research R10): the active subcategories of "Kommissionsware"
/// with their active articles, sorted by name and without empty groups; a missing selling price is <c>null</c>; "kein Kundenrabatt" follows
/// the category or its parent. Permission <c>pos.sell</c>: no token → 401, a caller without it → 403.
/// </summary>
public sealed class CommissionArticlesEndpointTests : IDisposable
{
    private const string Url = "/api/pos/commission-articles";

    private readonly KilianFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static int _clearingNumber = 3100;

    private async Task<Guid> SubcategoryOnAccountAsync(string name, bool noCustomerDiscount = false) =>
        await PosTestData.SeedCommissionCategoryAsync(
            _factory,
            await PosTestData.SeedClearingAccountAsync(_factory, (short)Interlocked.Increment(ref _clearingNumber)),
            name,
            noCustomerDiscount);

    private async Task<Guid> ArticleAsync(Guid categoryId, string name, decimal? sellingPrice = 3.50m, bool active = true)
    {
        var id = await PosTestData.SeedCommissionArticleAsync(_factory, categoryId, name, sellingPrice: sellingPrice);
        if (!active)
        {
            await PosTestData.SetArticleActiveAsync(_factory, id, false);
        }

        return id;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(Caller caller)
    {
        using var client = _factory.CreateClientAs(caller);
        using var response = await client.GetAsync(Url);
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text.Length == 0 ? "null" : text);
        return (response.StatusCode, document.RootElement.Clone());
    }

    private async Task<JsonElement> GetOkAsync()
    {
        var (status, body) = await GetAsync(Caller.User);
        Assert.True(status == HttpStatusCode.OK, $"GET {Url}: {(int)status}");
        return body;
    }

    private static List<string> GroupNames(JsonElement body) =>
        body.EnumerateArray().Select(g => g.GetProperty("name").GetString()!).ToList();

    private static JsonElement Group(JsonElement body, string name) =>
        body.EnumerateArray().Single(g => g.GetProperty("name").GetString() == name);

    private static List<string> ArticleNames(JsonElement group) =>
        group.GetProperty("articles").EnumerateArray().Select(a => a.GetProperty("name").GetString()!).ToList();

    [Fact]
    public async Task NothingSetUp_ReturnsAnEmptyList()
    {
        var body = await GetOkAsync();

        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Empty(body.EnumerateArray());
    }

    [Fact]
    public async Task GroupsAreSortedByName_ArticlesWithinByName_IgnoringCapitals()
    {
        var keramik = await SubcategoryOnAccountAsync("Keramik");
        var karten = await SubcategoryOnAccountAsync("karten");
        await ArticleAsync(keramik, "Vase");
        await ArticleAsync(karten, "Zebra-Karte");
        await ArticleAsync(karten, "apfel-Karte");
        await ArticleAsync(karten, "Mond-Karte");

        var body = await GetOkAsync();

        Assert.Equal(new[] { "karten", "Keramik" }, GroupNames(body));
        Assert.Equal(new[] { "apfel-Karte", "Mond-Karte", "Zebra-Karte" }, ArticleNames(Group(body, "karten")));
    }

    [Fact]
    public async Task InactiveArticlesAndSubcategories_AreLeftOut()
    {
        var karten = await SubcategoryOnAccountAsync("Karten");
        await ArticleAsync(karten, "Aktiv");
        await ArticleAsync(karten, "Inaktiv", active: false);

        var inactiveGroup = await SubcategoryOnAccountAsync("Archiv");
        await ArticleAsync(inactiveGroup, "Alt");
        await PosTestData.ExecuteAsync(_factory, "UPDATE Categories SET IsActive = 0 WHERE Id = @id", ("@id", inactiveGroup));

        var body = await GetOkAsync();

        Assert.Equal(new[] { "Karten" }, GroupNames(body));
        Assert.Equal(new[] { "Aktiv" }, ArticleNames(Group(body, "Karten")));
    }

    [Fact]
    public async Task SubcategoriesWithoutActiveArticles_AreLeftOut()
    {
        var empty = await SubcategoryOnAccountAsync("Leer");
        var onlyInactive = await SubcategoryOnAccountAsync("Nur inaktiv");
        await ArticleAsync(onlyInactive, "Weg", active: false);
        var filled = await SubcategoryOnAccountAsync("Gefüllt");
        await ArticleAsync(filled, "Da");

        var body = await GetOkAsync();

        Assert.Equal(new[] { "Gefüllt" }, GroupNames(body));
        Assert.DoesNotContain(body.EnumerateArray(), g => g.GetProperty("id").GetString() == empty.ToString());
        Assert.DoesNotContain(body.EnumerateArray(), g => g.GetProperty("id").GetString() == onlyInactive.ToString());
    }

    [Fact]
    public async Task ArticleWithoutStoredPrice_ReturnsNullSellingPrice()
    {
        var karten = await SubcategoryOnAccountAsync("Karten");
        await ArticleAsync(karten, "Freier Preis", sellingPrice: null);
        await ArticleAsync(karten, "Mit Preis", sellingPrice: 3.50m);

        var body = await GetOkAsync();

        var articles = Group(body, "Karten").GetProperty("articles").EnumerateArray().ToDictionary(
            a => a.GetProperty("name").GetString()!,
            a => a.GetProperty("sellingPrice"));
        Assert.Equal(JsonValueKind.Null, articles["Freier Preis"].ValueKind);
        Assert.Equal(3.50m, articles["Mit Preis"].GetDecimal());
    }

    [Fact]
    public async Task CustomerDiscountEligibility_FollowsTheSubcategoryAndItsParent()
    {
        await PosTestData.ExecuteAsync(
            _factory, "UPDATE Categories SET NoCustomerDiscount = 1 WHERE Id = @id", ("@id", Category.CommissionId));
        var underParentRule = await SubcategoryOnAccountAsync("Unter Regel");
        await ArticleAsync(underParentRule, "Karte A");
        var ownRule = await SubcategoryOnAccountAsync("Eigene Regel", noCustomerDiscount: true);
        await ArticleAsync(ownRule, "Karte B");

        var body = await GetOkAsync();

        Assert.False(Article(body, "Unter Regel", "Karte A").GetProperty("customerDiscountEligible").GetBoolean());
        Assert.False(Article(body, "Eigene Regel", "Karte B").GetProperty("customerDiscountEligible").GetBoolean());
    }

    [Fact]
    public async Task CustomerDiscountEligibility_IsTrueWithoutAnyRule()
    {
        var karten = await SubcategoryOnAccountAsync("Karten");
        await ArticleAsync(karten, "Karte");

        var body = await GetOkAsync();

        Assert.True(Article(body, "Karten", "Karte").GetProperty("customerDiscountEligible").GetBoolean());
    }

    private static JsonElement Article(JsonElement body, string group, string name) =>
        Group(body, group).GetProperty("articles").EnumerateArray().Single(a => a.GetProperty("name").GetString() == name);

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var (status, _) = await GetAsync(caller);

        Assert.Equal(expected, status);
    }
}
