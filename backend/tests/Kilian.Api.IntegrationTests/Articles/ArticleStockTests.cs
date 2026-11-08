using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// Stock on articles (User story 4, research R5, contracts/openapi.yaml <c>Article</c>, <c>ArticleDetails</c> and <c>listArticles</c>):
/// the read block, the list column and the stock filters. Stock is the ledger sum; drafts count for nothing. Ledger rows are written
/// through <see cref="StockApi.InsertFinalizedDelivery"/>, so every test brings its own vendor, articles and locations.
/// </summary>
public sealed class ArticleStockTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _stock;
    private readonly ArticleApi _articles;

    public ArticleStockTests(KilianFactory factory)
    {
        _stock = new StockApi(factory);
        _articles = _stock.Articles;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    /// <summary>A vendor with an article per name; returns their ids in that order.</summary>
    private async Task<(ArticleApi.Seed Seed, Guid[] Ids)> Articles(HttpClient admin, params string[] names)
    {
        var seed = await _articles.SeedMasterData(admin);
        var ids = new List<Guid>();
        foreach (var name in names)
        {
            var (id, _, _) = await _stock.CreateArticle(admin, seed, name);
            ids.Add(id);
        }

        return (seed, ids.ToArray());
    }

    private static async Task<JsonElement> ListOf(HttpClient client, string query)
    {
        var response = await client.GetAsync($"{ArticleApi.Url}?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private static Dictionary<Guid, JsonElement> ItemsById(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("id").GetGuid());

    [Fact]
    public async Task GetArticle_ShowsTheStockPerLocationAndTheTotal_SortedByLocationName_WithoutZeroSums()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Kerze"));
        var zulu = await _stock.CreateLocation(admin, $"Zulu {Guid.NewGuid():N}");
        var alpha = await _stock.CreateLocation(admin, $"Alpha {Guid.NewGuid():N}");
        var empty = await _stock.CreateLocation(admin, $"Mitte {Guid.NewGuid():N}");
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], zulu.Id, 1m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], alpha.Id, 2.5m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], empty.Id, 4m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], empty.Id, -4m);

        var response = await admin.GetAsync($"{ArticleApi.Url}/{ids[0]}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ArticleApi.ReadJson(response);
        var stock = body.GetProperty("stock");
        Assert.Equal(3.5m, stock.GetProperty("total").GetDecimal());
        Assert.Equal(3.5m, body.GetProperty("stockTotal").GetDecimal());
        var locations = stock.GetProperty("locations").EnumerateArray().ToArray();
        Assert.Equal([alpha.Id, zulu.Id], locations.Select(l => l.GetProperty("location").GetProperty("id").GetGuid()));
        Assert.Equal(2.5m, locations[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(1m, locations[1].GetProperty("quantity").GetDecimal());
        Assert.True(locations[0].GetProperty("location").GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task GetArticle_WithoutStock_HasZeroTotalAndNoLocations()
    {
        using var admin = _stock.Admin();
        var (_, ids) = await Articles(admin, StockApi.UniqueName("Leer"));

        var body = await ArticleApi.ReadJson(await admin.GetAsync($"{ArticleApi.Url}/{ids[0]}"));

        Assert.Equal(0m, body.GetProperty("stock").GetProperty("total").GetDecimal());
        Assert.Empty(body.GetProperty("stock").GetProperty("locations").EnumerateArray());
    }

    [Fact]
    public async Task Create_ReturnsTheStockBlockWithZero()
    {
        using var admin = _stock.Admin();
        var seed = await _articles.SeedMasterData(admin);

        var (id, _, _) = await _stock.CreateArticle(admin, seed, StockApi.UniqueName("Neu"));
        var body = await ArticleApi.ReadJson(await admin.GetAsync($"{ArticleApi.Url}/{id}"));

        Assert.Equal(0m, body.GetProperty("stockTotal").GetDecimal());
        Assert.Equal(0m, body.GetProperty("stock").GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Drafts_AreNotCounted()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Entwurf"));
        var (location, _) = await _stock.CreateLocation(admin);
        var draft = await _stock.CreateDraft(admin, StockApi.Delivery(seed.VendorId, [location], StockApi.Line(Guid.NewGuid(), ids[0], (location, "9"))));

        var body = await ArticleApi.ReadJson(await admin.GetAsync($"{ArticleApi.Url}/{ids[0]}"));
        var list = ItemsById(await ListOf(admin, $"vendorId={seed.VendorId}"));

        Assert.NotEqual(Guid.Empty, draft.Id);
        Assert.Equal(0m, body.GetProperty("stock").GetProperty("total").GetDecimal());
        Assert.Equal(0m, list[ids[0]].GetProperty("stockTotal").GetDecimal());
    }

    [Fact]
    public async Task List_ItemsCarryTheTotal_AndAnotherLocationOnlyWithTheFilter()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Liste"));
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], location, 3m);

        var plain = ItemsById(await ListOf(admin, $"vendorId={seed.VendorId}"));
        var filtered = ItemsById(await ListOf(admin, $"vendorId={seed.VendorId}&stockLocationId={location}"));

        Assert.Equal(3m, plain[ids[0]].GetProperty("stockTotal").GetDecimal());
        Assert.False(plain[ids[0]].TryGetProperty("stockAtLocation", out _));
        Assert.Equal(3m, filtered[ids[0]].GetProperty("stockAtLocation").GetDecimal());
    }

    [Fact]
    public async Task StockFilter_InStock_NoStock_AndAll()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Bestand"), StockApi.UniqueName("Bestand"), StockApi.UniqueName("Bestand"));
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], location, 2m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[1], location, 1m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[1], location, -1m);

        var inStock = await ListOf(admin, $"vendorId={seed.VendorId}&stock=inStock");
        var noStock = await ListOf(admin, $"vendorId={seed.VendorId}&stock=noStock");
        var all = await ListOf(admin, $"vendorId={seed.VendorId}&stock=all");

        Assert.Equal([ids[0]], ItemsById(inStock).Keys);
        Assert.Equal(1, inStock.GetProperty("matchCount").GetInt32());
        Assert.Equal(new HashSet<Guid> { ids[1], ids[2] }, ItemsById(noStock).Keys.ToHashSet());
        Assert.Equal(3, all.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task StockFilter_Negative_KeepsOnlyTheArticlesWithATotalBelowZero()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(
            admin,
            StockApi.UniqueName("Negativ"),
            StockApi.UniqueName("Negativ"),
            StockApi.UniqueName("Negativ"),
            StockApi.UniqueName("Negativ"));
        var (shelf, _) = await _stock.CreateLocation(admin);
        var (cellar, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], shelf, 2m);
        // Total -2 at one location: a booking may take the stock below 0 (research R16).
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[1], shelf, 1m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[1], shelf, -3m);
        // Total -2 across two locations: the filter sums the locations, as the total does.
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[2], shelf, 1m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[2], cellar, -3m);
        // Total 0: neither negative nor in stock.
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[3], shelf, 4m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[3], shelf, -4m);

        var negative = await ListOf(admin, $"vendorId={seed.VendorId}&stock=negative");
        var inStock = await ListOf(admin, $"vendorId={seed.VendorId}&stock=inStock");
        var noStock = await ListOf(admin, $"vendorId={seed.VendorId}&stock=noStock");

        Assert.Equal(new HashSet<Guid> { ids[1], ids[2] }, ItemsById(negative).Keys.ToHashSet());
        Assert.Equal(2, negative.GetProperty("matchCount").GetInt32());
        Assert.Equal(-2m, ItemsById(negative)[ids[1]].GetProperty("stockTotal").GetDecimal());
        Assert.Equal(-2m, ItemsById(negative)[ids[2]].GetProperty("stockTotal").GetDecimal());
        Assert.Equal([ids[0]], ItemsById(inStock).Keys);
        Assert.Equal([ids[3]], ItemsById(noStock).Keys);
    }

    [Fact]
    public async Task StockFilter_Negative_ExcludesTheArticlesThatAreStillInStock()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Positiv"));
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], location, 1m);

        var negative = await ListOf(admin, $"vendorId={seed.VendorId}&stock=negative");

        Assert.Equal(0, negative.GetProperty("matchCount").GetInt32());
        Assert.Empty(negative.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task StockLocationFilter_KeepsTheArticlesWithStockThere()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Ort"), StockApi.UniqueName("Ort"));
        var (shelf, _) = await _stock.CreateLocation(admin);
        var (cellar, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], shelf, 1m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[1], cellar, 5m);

        var list = await ListOf(admin, $"vendorId={seed.VendorId}&stockLocationId={shelf}");

        Assert.Equal([ids[0]], ItemsById(list).Keys);
        Assert.Equal(1m, ItemsById(list)[ids[0]].GetProperty("stockAtLocation").GetDecimal());
    }

    [Fact]
    public async Task StockFilter_CombinesWithTheOtherFiltersAndPaging()
    {
        using var admin = _stock.Admin();
        var (seed, ids) = await Articles(admin, StockApi.UniqueName("Kombi"), StockApi.UniqueName("Kombi"), StockApi.UniqueName("Kombi"));
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], location, 1m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[1], location, 1m);

        var page = await ListOf(admin, $"vendorId={seed.VendorId}&stock=inStock&page=1");
        var beyond = await ListOf(admin, $"vendorId={seed.VendorId}&stock=inStock&page=9");

        Assert.Equal(2, page.GetProperty("matchCount").GetInt32());
        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        Assert.Equal(1, beyond.GetProperty("page").GetInt32());
    }

    [Theory]
    [InlineData("stock=foo", "stock")]
    [InlineData("stock=negatives", "stock")]
    [InlineData("stock=", null)]
    [InlineData("stockLocationId=nicht-eine-id", "stockLocationId")]
    public async Task InvalidStockParameters_AreRefused(string query, string? field)
    {
        using var admin = _stock.Admin();

        var response = await admin.GetAsync($"{ArticleApi.Url}?{query}");

        if (field is null)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return;
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], ArticleApi.Errors(await ArticleApi.ReadJson(response), field));
    }

    [Fact]
    public async Task StockFilter_ByAnUser_IsAllowed()
    {
        using var user = _stock.As(Caller.User);

        var response = await user.GetAsync($"{ArticleApi.Url}?stock=inStock");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
