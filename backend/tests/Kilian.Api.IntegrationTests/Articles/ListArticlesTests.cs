using System.Net;
using System.Text.Json;
using Kilian.Api.Articles;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// <c>GET /api/articles</c> (US3; research R4, contracts/openapi.yaml <c>listArticles</c>): the paged list and the advanced search share it.
/// All tests of this class share one database, so each test seeds its own vendor and categories (<see cref="Master"/>) and filters on them.
/// Articles are seeded directly through <see cref="KilianDbContext"/> for speed; their history is not needed by the list.
/// </summary>
public sealed class ListArticlesTests : IClassFixture<KilianFactory>
{
    private const int PageSize = 50;

    private static long _ean = 900_000_000_000;

    private readonly KilianFactory _factory;
    private readonly ArticleApi _api;

    public ListArticlesTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new ArticleApi(factory);
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    /// <summary>One article to seed: name, selling price, activity, an optional EAN and the buying price (1.50 unless a test needs another).</summary>
    private sealed record Row(string Name, decimal SellingPrice = 10m, bool IsActive = true, string? Ean = null, decimal BuyingPrice = 1.50m);

    /// <summary>A vendor, a parent category with one leaf and an account, all active, created through the API.</summary>
    private async Task<ArticleApi.Seed> Master()
    {
        using var admin = _api.Admin();
        return await _api.SeedMasterData(admin);
    }

    /// <summary>Inserts the articles in the given order (so their numbers ascend, for up to 10 rows) and returns their ids in that order.</summary>
    private async Task<Guid[]> Insert(Guid vendorId, Guid categoryId, IEnumerable<Row> rows)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var articles = new List<Article>();
        foreach (var row in rows)
        {
            var article = new Article
            {
                Name = row.Name,
                VendorId = vendorId,
                CategoryId = categoryId,
                BuyingPrice = row.BuyingPrice,
                SellingPrice = row.SellingPrice,
                IsActive = row.IsActive,
            };
            if (row.Ean is not null)
            {
                article.Eans.Add(new ArticleEan { Ean = row.Ean });
            }

            articles.Add(article);
        }

        if (articles.Count <= 10)
        {
            // A batched insert does not guarantee that identity values ascend in the order of the rows; tests that sort by number need it.
            foreach (var article in articles)
            {
                db.Articles.Add(article);
                await db.SaveChangesAsync();
            }
        }
        else
        {
            db.Articles.AddRange(articles);
            await db.SaveChangesAsync();
        }

        return articles.Select(article => article.Id).ToArray();
    }

    /// <summary><paramref name="count"/> articles with names that differ in capitalisation only in pairs, and selling prices 1 to <paramref name="count"/>.</summary>
    private static IEnumerable<Row> Many(int count) =>
        Enumerable.Range(1, count).Select(i => new Row($"{(i % 2 == 0 ? "KERZE" : "Kerze")} {i:D3}", SellingPrice: i));

    /// <summary>A valid-looking 13-digit EAN, unique within this test class.</summary>
    private static string NewEan() => "9" + Interlocked.Increment(ref _ean).ToString("D12");

    /// <summary>The query string for the given parameters; values are escaped.</summary>
    private static string Query(params (string Key, string Value)[] parameters) =>
        "?" + string.Join("&", parameters.Select(parameter => $"{parameter.Key}={Uri.EscapeDataString(parameter.Value)}"));

    private static string VendorQuery(Guid vendorId, params (string Key, string Value)[] parameters) =>
        Query([("vendorId", vendorId.ToString()), .. parameters]);

    private static async Task<JsonElement> List(HttpClient client, string query)
    {
        var response = await client.GetAsync($"{Url}{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static JsonElement[] Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();

    private static string[] Names(JsonElement page) => Items(page).Select(item => item.GetProperty("name").GetString()!).ToArray();

    private static Guid[] Ids(JsonElement page) => Items(page).Select(item => item.GetProperty("id").GetGuid()).ToArray();

    private static decimal[] Prices(JsonElement page) =>
        Items(page).Select(item => item.GetProperty("sellingPrice").GetDecimal()).Order().ToArray();

    private static decimal[] BuyingPrices(JsonElement page) =>
        Items(page).Select(item => item.GetProperty("buyingPrice").GetDecimal()).Order().ToArray();

    private static int Int(JsonElement page, string property) => page.GetProperty(property).GetInt32();

    private Task<int> AllArticles() => _api.Scalar<int>("SELECT COUNT(*) FROM Articles");

    [Fact]
    public async Task Response_IsAnArticlePage_WithPageSizeAndCounts()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId, Many(120));
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId));

        Assert.Equal(1, Int(page, "page"));
        Assert.Equal(PageSize, Int(page, "pageSize"));
        Assert.Equal(3, Int(page, "pageCount"));
        Assert.Equal(120, Int(page, "matchCount"));
        Assert.Equal(await AllArticles(), Int(page, "totalCount"));
        Assert.Equal(PageSize, Items(page).Length);
        var first = Items(page)[0];
        Assert.Equal(seed.VendorId, first.GetProperty("vendor").GetProperty("id").GetGuid());
        Assert.False(string.IsNullOrEmpty(first.GetProperty("category").GetProperty("displayName").GetString()));
        Assert.False(first.TryGetProperty("articleNumber", out _));
        Assert.True(first.TryGetProperty("etag", out _));
    }

    [Fact]
    public async Task Sort_IsByNameIgnoringCapitalisation_ThenId()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Birne"),
            new Row("apfel"),
            new Row("APFEL"),
            new Row("Cherry"),
            new Row("bernstein"),
        ]);
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId));

        Assert.Equal(new[] { "apfel", "apfel", "bernstein", "birne", "cherry" }, Names(page).Select(name => name.ToLowerInvariant()));
        var again = await List(admin, VendorQuery(seed.VendorId));
        Assert.Equal(Ids(page), Ids(again));
    }

    [Fact]
    public async Task Sort_HoldsAcrossAllPages()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId, Many(120));
        using var admin = _api.Admin();

        var all = new List<(string Name, Guid Id)>();
        for (var page = 1; page <= 3; page++)
        {
            var json = await List(admin, VendorQuery(seed.VendorId, ("page", page.ToString())));
            all.AddRange(Items(json).Select(item => (item.GetProperty("name").GetString()!, item.GetProperty("id").GetGuid())));
        }

        Assert.Equal(120, all.Count);
        Assert.Equal(120, all.Select(article => article.Id).Distinct().Count());
        for (var i = 1; i < all.Count; i++)
        {
            Assert.True(
                string.Compare(all[i - 1].Name, all[i].Name, StringComparison.OrdinalIgnoreCase) <= 0,
                $"'{all[i - 1].Name}' must come before '{all[i].Name}'");
        }
    }

    [Fact]
    public async Task Page_BeyondTheLastPage_ReturnsTheLastPage()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId, Many(120));
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId, ("page", "99")));

        Assert.Equal(3, Int(page, "page"));
        Assert.Equal(3, Int(page, "pageCount"));
        Assert.Equal(20, Items(page).Length);
    }

    [Fact]
    public async Task Pages_HoldTheirOwnArticles_And_TogetherAllMatches()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId, Many(120));
        using var admin = _api.Admin();

        var first = await List(admin, VendorQuery(seed.VendorId, ("page", "1")));
        var second = await List(admin, VendorQuery(seed.VendorId, ("page", "2")));
        var third = await List(admin, VendorQuery(seed.VendorId, ("page", "3")));

        Assert.Equal(PageSize, Items(second).Length);
        Assert.Equal(20, Items(third).Length);
        var ids = Ids(first).Concat(Ids(second)).Concat(Ids(third)).ToArray();
        Assert.Equal(120, ids.Distinct().Count());
    }

    [Fact]
    public async Task NoMatches_IsOnePageWithZeroMatches()
    {
        using var admin = _api.Admin();

        var page = await List(admin, Query(("vendorId", Guid.NewGuid().ToString())));

        Assert.Equal(1, Int(page, "page"));
        Assert.Equal(1, Int(page, "pageCount"));
        Assert.Equal(0, Int(page, "matchCount"));
        Assert.Empty(Items(page));
        Assert.Equal(await AllArticles(), Int(page, "totalCount"));
    }

    [Fact]
    public async Task ExactlyFiftyMatches_IsOnePage()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId, Many(50));
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId));

        Assert.Equal(1, Int(page, "pageCount"));
        Assert.Equal(50, Int(page, "matchCount"));
        Assert.Equal(50, Items(page).Length);
    }

    [Fact]
    public async Task Search_Q_MatchesANameSubstring_IgnoringCase()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Stumpenkerze rot"),
            new Row("Kerzenhalter"),
            new Row("KERZENLICHT"),
            new Row("Teller"),
        ]);
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId, ("q", "kerze")));

        Assert.Equal(3, Int(page, "matchCount"));
        Assert.Equal(new[] { "Kerzenhalter", "KERZENLICHT", "Stumpenkerze rot" }, Names(page));
    }

    [Fact]
    public async Task Search_Q_MatchesAnEanContainingItsDigits_SpacesAndHyphensRemoved()
    {
        var seed = await Master();
        var ean = NewEan();
        var ids = await Insert(seed.VendorId, seed.CategoryId, [new Row("Artikel A"), new Row("Artikel B", Ean: ean)]);
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId, ("q", $"{ean[4..7]}-{ean[7..10]} ")));

        Assert.Equal(1, Int(page, "matchCount"));
        Assert.Equal(new[] { ids[1] }, Ids(page));
    }

    [Fact]
    public async Task Search_Q_ThirteenDigits_IsAnExactEanMatch()
    {
        var seed = await Master();
        var ean = NewEan();
        var other = NewEan();
        var ids = await Insert(seed.VendorId, seed.CategoryId, [new Row("Artikel A", Ean: ean), new Row("Artikel B", Ean: other)]);
        using var admin = _api.Admin();

        var exact = await List(admin, VendorQuery(seed.VendorId, ("q", ean)));
        var contained = await List(admin, VendorQuery(seed.VendorId, ("q", ean[..12])));

        Assert.Equal(new[] { ids[0] }, Ids(exact));
        Assert.Contains(ids[0], Ids(contained));
    }

    [Fact]
    public async Task Search_Q_MatchesNameOrEan()
    {
        var seed = await Master();
        var ean = NewEan();
        var ids = await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Kerze blau"),
            new Row("Teller", Ean: ean),
            new Row("Kerzenteller"),
        ]);
        using var admin = _api.Admin();

        var byName = await List(admin, VendorQuery(seed.VendorId, ("q", "kerze")));
        var byEan = await List(admin, VendorQuery(seed.VendorId, ("q", ean)));

        Assert.Equal(new[] { ids[0], ids[2] }, Ids(byName));
        Assert.Equal(new[] { ids[1] }, Ids(byEan));
    }

    [Fact]
    public async Task Name_EveryWordMustBeContained_InAnyOrder_IgnoringCase()
    {
        var seed = await Master();
        var ids = await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Stumpenkerze rot gross"),
            new Row("Teller gross blau"),
            new Row("Kerze ROT klein"),
        ]);
        using var admin = _api.Admin();

        var anyCase = await List(admin, VendorQuery(seed.VendorId, ("name", "ROT")));
        var reversed = await List(admin, VendorQuery(seed.VendorId, ("name", "gross rot")));
        var inOrder = await List(admin, VendorQuery(seed.VendorId, ("name", "rot gross")));
        var spaced = await List(admin, VendorQuery(seed.VendorId, ("name", "  rot   klein ")));
        var missing = await List(admin, VendorQuery(seed.VendorId, ("name", "gelb")));

        Assert.Equal(new[] { ids[2], ids[0] }, Ids(anyCase));
        Assert.Equal(new[] { ids[0] }, Ids(reversed));
        Assert.Equal(new[] { ids[0] }, Ids(inOrder));
        Assert.Equal(new[] { ids[2] }, Ids(spaced));
        Assert.Empty(Ids(missing));
    }

    [Fact]
    public async Task VendorId_ReturnsOnlyThatVendorsArticles()
    {
        var a = await Master();
        var b = await Master();
        await Insert(a.VendorId, a.CategoryId, Many(3));
        await Insert(b.VendorId, b.CategoryId, Many(2));
        using var admin = _api.Admin();

        var pageA = await List(admin, VendorQuery(a.VendorId));
        var pageB = await List(admin, VendorQuery(b.VendorId));

        Assert.Equal(3, Int(pageA, "matchCount"));
        Assert.All(Items(pageA), item => Assert.Equal(a.VendorId, item.GetProperty("vendor").GetProperty("id").GetGuid()));
        Assert.Equal(2, Int(pageB, "matchCount"));
    }

    [Fact]
    public async Task CategoryId_LeafOnlyItsOwn_ParentIncludesItsSubcategories()
    {
        var seed = await Master();
        using var admin = _api.Admin();
        var second = await new CategoryApi(_api.Factory).CreateCategory(admin, seed.AccountId, seed.ParentId);
        await Insert(seed.VendorId, seed.CategoryId, Many(3));
        await Insert(seed.VendorId, second.Id, Many(2));

        var leaf = await List(admin, Query(("categoryId", seed.CategoryId.ToString())));
        var parent = await List(admin, Query(("categoryId", seed.ParentId.ToString())));

        Assert.Equal(3, Int(leaf, "matchCount"));
        Assert.Equal(5, Int(parent, "matchCount"));
    }

    [Fact]
    public async Task SellingPriceRange_IsInclusive_AndEitherBoundMayBeOpen()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Preis 1", 1m),
            new Row("Preis 5", 5m),
            new Row("Preis 10", 10m),
            new Row("Preis 20", 20m),
        ]);
        using var admin = _api.Admin();

        var between = await List(admin, VendorQuery(seed.VendorId, ("sellingPriceFrom", "5"), ("sellingPriceTo", "10")));
        var fromOnly = await List(admin, VendorQuery(seed.VendorId, ("sellingPriceFrom", "10")));
        var toOnly = await List(admin, VendorQuery(seed.VendorId, ("sellingPriceTo", "5")));

        Assert.Equal(new[] { 5m, 10m }, Prices(between));
        Assert.Equal(new[] { 10m, 20m }, Prices(fromOnly));
        Assert.Equal(new[] { 1m, 5m }, Prices(toOnly));
    }

    [Theory]
    [InlineData("sellingPriceFrom", "0")]
    [InlineData("sellingPriceTo", "99999.99")]
    [InlineData("buyingPriceFrom", "0")]
    [InlineData("buyingPriceTo", "99999.99")]
    public async Task APriceFilter_ExcludesArticlesWithoutThatPrice(string filter, string value)
    {
        var seed = await Master();
        using var admin = _api.Admin();
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, seed.AccountId);
        var priced = await PosTestData.SeedCommissionArticleAsync(_factory, category, ArticleApi.UniqueName(), buyingPrice: 2m, sellingPrice: 3m);
        var free = await PosTestData.SeedCommissionArticleAsync(_factory, category, ArticleApi.UniqueName());

        var all = Ids(await List(admin, Query(("categoryId", category.ToString()))));
        var filtered = Ids(await List(admin, Query(("categoryId", category.ToString()), (filter, value))));

        Assert.Equal(new[] { priced, free }.Order(), all.Order());
        Assert.Equal([priced], filtered);
    }

    [Fact]
    public async Task Status_DefaultsToActive_AndAcceptsInactiveAndAll()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Aktiv 1"),
            new Row("Aktiv 2"),
            new Row("Aktiv 3"),
            new Row("Inaktiv 1", IsActive: false),
            new Row("Inaktiv 2", IsActive: false),
        ]);
        using var admin = _api.Admin();

        var defaults = await List(admin, VendorQuery(seed.VendorId));
        var inactive = await List(admin, VendorQuery(seed.VendorId, ("status", "inactive")));
        var all = await List(admin, VendorQuery(seed.VendorId, ("status", "all")));

        Assert.Equal(3, Int(defaults, "matchCount"));
        Assert.All(Items(defaults), item => Assert.True(item.GetProperty("isActive").GetBoolean()));
        Assert.Equal(2, Int(inactive, "matchCount"));
        Assert.All(Items(inactive), item => Assert.False(item.GetProperty("isActive").GetBoolean()));
        Assert.Equal(5, Int(all, "matchCount"));
    }

    [Fact]
    public async Task Criteria_AreCombined_WithAnd()
    {
        var seed = await Master();
        var ids = await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Kerze rot", 2m),
            new Row("Kerze gelb", 8m),
            new Row("Teller rot", 2m),
            new Row("Kerze rot gross", 30m),
            new Row("Kerze rot alt", 3m, IsActive: false),
        ]);
        using var admin = _api.Admin();
        var criteria = new[] { ("q", "kerze"), ("name", "rot"), ("sellingPriceTo", "10") };

        var active = await List(admin, VendorQuery(seed.VendorId, criteria));
        var all = await List(admin, VendorQuery(seed.VendorId, [.. criteria, ("status", "all")]));

        Assert.Equal(new[] { ids[0] }, Ids(active));
        Assert.Equal(new[] { ids[0], ids[4] }, Ids(all));
    }

    [Fact]
    public async Task BuyingPriceRange_IsInclusive_AndEitherBoundMayBeOpen()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Einkauf 1", BuyingPrice: 1m),
            new Row("Einkauf 5", BuyingPrice: 5m),
            new Row("Einkauf 10", BuyingPrice: 10m),
            new Row("Einkauf 20", BuyingPrice: 20m),
        ]);
        using var admin = _api.Admin();

        var between = await List(admin, VendorQuery(seed.VendorId, ("buyingPriceFrom", "5"), ("buyingPriceTo", "10")));
        var fromOnly = await List(admin, VendorQuery(seed.VendorId, ("buyingPriceFrom", "10")));
        var toOnly = await List(admin, VendorQuery(seed.VendorId, ("buyingPriceTo", "5")));

        Assert.Equal(new[] { 5m, 10m }, BuyingPrices(between));
        Assert.Equal(new[] { 10m, 20m }, BuyingPrices(fromOnly));
        Assert.Equal(new[] { 1m, 5m }, BuyingPrices(toOnly));
    }

    [Fact]
    public async Task BuyingAndSellingRanges_FilterIndependently()
    {
        var seed = await Master();
        await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Spanne A", SellingPrice: 20m, BuyingPrice: 5m),
            new Row("Spanne B", SellingPrice: 4m, BuyingPrice: 15m),
            new Row("Spanne C", SellingPrice: 20m, BuyingPrice: 15m),
        ]);
        using var admin = _api.Admin();

        var page = await List(admin, VendorQuery(seed.VendorId, ("buyingPriceFrom", "10"), ("sellingPriceTo", "10")));

        Assert.Equal(new[] { "Spanne B" }, Names(page));
    }

    [Fact]
    public async Task Ean_Pattern_QuestionMarkMatchesExactlyOneDigit_AndTheRestIsContained()
    {
        var seed = await Master();
        // A and B differ only in their last digit, C differs in the sixth digit, D is an EAN-8 with only 8 digits.
        var ids = await Insert(seed.VendorId, seed.CategoryId,
        [
            new Row("Pattern A", Ean: "4006381333931"),
            new Row("Pattern B", Ean: "4006381333932"),
            new Row("Pattern C", Ean: "4006391333931"),
            new Row("Pattern D", Ean: "40063813"),
        ]);
        using var admin = _api.Admin();

        // Each "?" is one digit: A and B match (the last "?" takes 1 or 2), C does not (its sixth digit differs).
        var withQuestionMarks = await List(admin, VendorQuery(seed.VendorId, ("ean", "400638?33393?")));
        // All thirteen digits: exactly A.
        var exact = await List(admin, VendorQuery(seed.VendorId, ("ean", "4006381333931")));
        // Digits only, anywhere in the EAN: "333931" ends A and C.
        var partial = await List(admin, VendorQuery(seed.VendorId, ("ean", "333931")));
        // Two "?" need two digits after "4006381": A and B have them, the EAN-8 "40063813" has only two digits there and does not match.
        var twoQuestionMarks = await List(admin, VendorQuery(seed.VendorId, ("ean", "4006381??")));

        // Results come in name order, and the names here sort like the rows above.
        Assert.Equal(new[] { ids[0], ids[1] }, Ids(withQuestionMarks));
        Assert.Equal(new[] { ids[0] }, Ids(exact));
        Assert.Equal(new[] { ids[0], ids[2] }, Ids(partial));
        Assert.Equal(new[] { ids[0], ids[1] }, Ids(twoQuestionMarks));
    }

    [Fact]
    public async Task Ean_CombinesWithNameVendorParentCategoryAndStatus()
    {
        var a = await Master();
        var b = await Master();
        var ids = await Insert(a.VendorId, a.CategoryId,
        [
            new Row("Kerze rot", Ean: "5500000000011"),
            new Row("Kerze rot alt", IsActive: false, Ean: "5500000000028"),
            new Row("Teller rot", Ean: "5500000000035"),
            new Row("Kerze ohne EAN"),
        ]);
        await Insert(b.VendorId, b.CategoryId, [new Row("Kerze rot", Ean: "5500000000042")]);
        using var admin = _api.Admin();
        var ean = ("ean", "5500000000?");

        var active = await List(admin, VendorQuery(a.VendorId, ean, ("name", "kerze")));
        var all = await List(admin, VendorQuery(a.VendorId, ean, ("name", "kerze"), ("status", "all")));
        var inactive = await List(admin, VendorQuery(a.VendorId, ean, ("name", "kerze"), ("status", "inactive")));
        var byParent = await List(admin, Query(ean, ("vendorId", a.VendorId.ToString()), ("categoryId", a.ParentId.ToString()), ("name", "kerze")));

        Assert.Equal(new[] { ids[0] }, Ids(active));
        Assert.Equal(new[] { ids[0], ids[1] }, Ids(all));
        Assert.Equal(new[] { ids[1] }, Ids(inactive));
        Assert.Equal(new[] { ids[0] }, Ids(byParent));
    }

    [Theory]
    [InlineData("?page=abc", "page", "invalidNumber")]
    [InlineData("?page=0", "page", "outOfRange")]
    [InlineData("?status=deleted", "status", "invalidValue")]
    [InlineData("?sellingPriceFrom=abc", "sellingPriceFrom", "invalidNumber")]
    [InlineData("?sellingPriceTo=-1", "sellingPriceTo", "outOfRange")]
    [InlineData("?sellingPriceFrom=10&sellingPriceTo=5", "sellingPriceFrom", "rangeReversed")]
    [InlineData("?name=a%20b%20c%20d%20e%20f%20g%20h%20i%20j%20k", "name", "tooManyWords")]
    [InlineData("?vendorId=not-a-guid", "vendorId", "invalidValue")]
    [InlineData("?buyingPriceFrom=abc", "buyingPriceFrom", "invalidNumber")]
    [InlineData("?buyingPriceFrom=10&buyingPriceTo=5", "buyingPriceFrom", "rangeReversed")]
    [InlineData("?buyingPriceTo=-1", "buyingPriceTo", "outOfRange")]
    [InlineData("?ean=40063a", "ean", "invalidPattern")]
    [InlineData("?ean=4006381333931%3F", "ean", "invalidPattern")]
    [InlineData("?ean=12345678901234", "ean", "invalidPattern")]
    public async Task InvalidCriteria_Return400WithTheFieldCode(string query, string field, string code)
    {
        using var admin = _api.Admin();

        var response = await admin.GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(new[] { code }, Errors(problem, field));
    }

    /// <summary>
    /// <c>customerDiscountEligible</c> of the list and of the advanced search (research R11): false when the article's category or its
    /// parent is marked "kein Kundenrabatt", true otherwise. The search picks an article through the same answer, so it needs the field too.
    /// </summary>
    [Fact]
    public async Task ListAndSearch_CarryCustomerDiscountEligible_FalseOnlyForMarkedCategoryOrParent()
    {
        var seed = await Master();
        var categories = new CategoryApi(_factory);
        using var admin = _api.Admin();

        var markedLeaf = await categories.CreateCategory(admin, seed.AccountId, seed.ParentId);
        await categories.Execute("UPDATE Categories SET NoCustomerDiscount = 1 WHERE Id = @id", ("@id", markedLeaf.Id));
        var markedParent = await categories.CreateCategory(admin, seed.AccountId);
        await categories.Execute("UPDATE Categories SET NoCustomerDiscount = 1 WHERE Id = @id", ("@id", markedParent.Id));
        var leafOfMarkedParent = await categories.CreateCategory(admin, seed.AccountId, markedParent.Id);

        var eligible = (await Insert(seed.VendorId, seed.CategoryId, [new Row("Eligible Kerze")]))[0];
        var excludedLeaf = (await Insert(seed.VendorId, markedLeaf.Id, [new Row("Excluded Leaf Kerze")]))[0];
        var excludedChild = (await Insert(seed.VendorId, leafOfMarkedParent.Id, [new Row("Excluded Child Kerze")]))[0];

        var expected = new Dictionary<Guid, bool> { [eligible] = true, [excludedLeaf] = false, [excludedChild] = false };
        var list = await List(admin, VendorQuery(seed.VendorId));
        foreach (var item in Items(list))
        {
            var id = item.GetProperty("id").GetGuid();
            if (expected.TryGetValue(id, out var want))
            {
                Assert.Equal(want, item.GetProperty("customerDiscountEligible").GetBoolean());
            }
        }
        Assert.Equal(3, Items(list).Count(item => expected.ContainsKey(item.GetProperty("id").GetGuid())));

        foreach (var (name, id) in new[] { ("Eligible Kerze", eligible), ("Excluded Leaf Kerze", excludedLeaf), ("Excluded Child Kerze", excludedChild) })
        {
            var search = await List(admin, VendorQuery(seed.VendorId, ("q", name)));
            var hit = Items(search).Single(item => item.GetProperty("id").GetGuid() == id);
            Assert.Equal(expected[id], hit.GetProperty("customerDiscountEligible").GetBoolean());
        }
    }
}
