using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Categories;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>Commission articles in <c>/api/articles</c> (feature 017, FR-005, FR-007 to FR-010).</summary>
public sealed class CommissionArticleTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly ArticleApi _api;

    public CommissionArticleTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new ArticleApi(factory);
        _ = factory.CreateClient();
    }

    private async Task<(Seed Commission, Seed Normal, HttpClient Admin)> Master()
    {
        var admin = _api.Admin();
        return (await _api.SeedCommissionMasterData(admin), await _api.SeedMasterData(admin), admin);
    }

    private async Task<(Guid Id, string ETag)> Create(HttpClient admin, JsonObject body)
    {
        var response = await admin.PostAsJsonAsync(Url, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> Put(HttpClient admin, Guid id, string etag, JsonObject body) =>
        admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", etag, body.ToJsonString()));

    private static JsonObject With(JsonObject body, params (string Key, JsonNode? Value)[] changes)
    {
        foreach (var (key, value) in changes)
        {
            body[key] = value;
        }

        return body;
    }

    private static JsonValueKind Kind(JsonElement body, string property) => body.GetProperty(property).ValueKind;

    private static async Task AssertConflict(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "categoryId"));
    }

    [Fact]
    public async Task Create_WithoutPrices_SavesThem_AsMissing_AndMarksTheArticle()
    {
        var (seed, _, admin) = await Master();
        using var client = admin;

        var (id, _) = await Create(admin, CommissionBody(seed));

        var details = await ReadJson(await admin.GetAsync($"{Url}/{id}"));
        Assert.True(details.GetProperty("isCommission").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Kind(details, "buyingPrice"));
        Assert.Equal(JsonValueKind.Null, Kind(details, "sellingPrice"));
        var item = (await ReadJson(await admin.GetAsync($"{Url}?vendorId={seed.VendorId}"))).GetProperty("items").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == id);
        Assert.True(item.GetProperty("isCommission").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Kind(item, "sellingPrice"));
        var fields = (await _api.History(admin, id)).EnumerateArray().Single().GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("field").GetString()).ToList();
        Assert.DoesNotContain("buyingPrice", fields);
        Assert.DoesNotContain("sellingPrice", fields);
    }

    [Theory]
    [InlineData(2.5, null)]
    [InlineData(null, 3.5)]
    [InlineData(2.5, 3.5)]
    public async Task Create_WithOneOrBothPrices_IsAccepted(double? buying, double? selling)
    {
        var (seed, _, admin) = await Master();
        using var client = admin;

        var response = await admin.PostAsJsonAsync(Url, CommissionBody(seed, buyingPrice: (decimal?)buying, sellingPrice: (decimal?)selling));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal((decimal?)buying, buying is null ? null : body.GetProperty("buyingPrice").GetDecimal());
        Assert.Equal((decimal?)selling, selling is null ? null : body.GetProperty("sellingPrice").GetDecimal());
    }

    [Theory]
    [InlineData("buyingPrice", "outOfRange", 0)]
    [InlineData("sellingPrice", "tooManyDecimals", 1.005)]
    public async Task Create_WithAnEnteredPriceOutsideTheRange_IsRefused(string field, string code, double value)
    {
        var (seed, _, admin) = await Master();
        using var client = admin;

        var response = await admin.PostAsJsonAsync(Url, With(CommissionBody(seed), (field, (decimal)value)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), field));
    }

    [Fact]
    public async Task ANormalArticle_StillNeedsBothPrices_OnCreateAndChange_AlsoBesideOtherErrors()
    {
        var (_, seed, admin) = await Master();
        using var client = admin;
        var (id, etag) = await Create(admin, Body(seed));
        var without = With(Body(seed), ("buyingPrice", null), ("sellingPrice", null));

        var created = await admin.PostAsJsonAsync(Url, without.DeepClone());
        var changed = await Put(admin, id, etag, (JsonObject)without.DeepClone());
        var withName = await admin.PostAsJsonAsync(Url, With((JsonObject)without.DeepClone(), ("name", "")));

        foreach (var response in new[] { created, changed, withName })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await ReadJson(response);
            Assert.Equal(["required"], Errors(problem, "buyingPrice"));
            Assert.Equal(["required"], Errors(problem, "sellingPrice"));
            if (response == withName)
            {
                Assert.Equal(["required"], Errors(problem, "name"));
            }
        }
    }

    [Fact]
    public async Task ACommissionArticle_WithOtherErrors_DoesNotRequirePrices()
    {
        var (seed, _, admin) = await Master();
        using var client = admin;

        var response = await admin.PostAsJsonAsync(Url, With(CommissionBody(seed), ("name", "")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ReadJson(response)).GetProperty("errors").EnumerateObject().Select(e => e.Name).ToList();
        Assert.Equal(["name"], errors);
    }

    [Fact]
    public async Task TheBuiltInCategory_TakesNoArticle_WithOrWithoutSubcategories()
    {
        // An own database, so the built-in category has no subcategory yet.
        using var factory = new KilianFactory();
        var api = new ArticleApi(factory);
        using var admin = api.Admin();
        var vendor = await admin.PostAsJsonAsync("/api/vendors", new { name = UniqueName("Kommittent"), calculationFactor = 2.5 });
        var vendorId = (await ReadJson(vendor)).GetProperty("id").GetGuid();
        var seed = new Seed(vendorId, "", Guid.Empty, Category.CommissionId, Category.CommissionId, "");

        await AssertConflict(await admin.PostAsJsonAsync(Url, Body(seed)), "builtInCategory");
        await AssertConflict(await admin.PostAsJsonAsync(Url, CommissionBody(seed)), "builtInCategory");

        var account = await PosTestData.SeedClearingAccountAsync(factory, 3001);
        await PosTestData.SeedCommissionCategoryAsync(factory, account);
        await AssertConflict(await admin.PostAsJsonAsync(Url, CommissionBody(seed)), "builtInCategory");
        Assert.Equal(0, await api.ArticleCount(vendorId));
    }

    [Fact]
    public async Task Change_IntoTheBuiltInCategory_IsRefused_FromBothSides()
    {
        var (commission, normal, admin) = await Master();
        using var client = admin;
        var (commissionId, commissionETag) = await Create(admin, CommissionBody(commission));
        var (normalId, normalETag) = await Create(admin, Body(normal));
        var builtIn = Category.CommissionId.ToString();

        await AssertConflict(await Put(admin, commissionId, commissionETag, With(CommissionBody(commission), ("categoryId", builtIn))), "builtInCategory");
        await AssertConflict(await Put(admin, normalId, normalETag, With(Body(normal), ("categoryId", builtIn))), "builtInCategory");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Change_FromNormalToCommissionGoods_IsRefused(bool withPrices)
    {
        var (commission, normal, admin) = await Master();
        using var client = admin;
        var (id, etag) = await Create(admin, Body(normal));
        var body = With(Body(normal), ("categoryId", commission.CategoryId.ToString()));
        if (!withPrices)
        {
            With(body, ("buyingPrice", null), ("sellingPrice", null));
        }

        await AssertConflict(await Put(admin, id, etag, body), "commissionBoundary");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Change_FromCommissionToNormalGoods_IsRefused(bool withPrices)
    {
        var (commission, normal, admin) = await Master();
        using var client = admin;
        var (id, etag) = await Create(admin, CommissionBody(commission));
        var body = With(Body(commission), ("categoryId", normal.CategoryId.ToString()));
        if (!withPrices)
        {
            With(body, ("buyingPrice", null), ("sellingPrice", null));
        }

        await AssertConflict(await Put(admin, id, etag, body), "commissionBoundary");
    }

    [Fact]
    public async Task Change_BetweenCommissionSubcategories_IsAllowed()
    {
        var (commission, _, admin) = await Master();
        using var client = admin;
        var (id, etag) = await Create(admin, CommissionBody(commission));
        var other = await PosTestData.SeedCommissionCategoryAsync(_factory, commission.AccountId);

        var response = await Put(admin, id, etag, With(CommissionBody(commission), ("categoryId", other.ToString())));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(other, (await ReadJson(response)).GetProperty("category").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Valuation_IsRefused_ForACommissionArticle_OnCreateAndChange()
    {
        var (seed, _, admin) = await Master();
        using var client = admin;
        var (id, etag) = await Create(admin, CommissionBody(seed));
        var body = With(CommissionBody(seed), ("valuation", 2m));

        var created = await admin.PostAsJsonAsync(Url, body.DeepClone());
        var changed = await Put(admin, id, etag, (JsonObject)body.DeepClone());

        foreach (var response in new[] { created, changed })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["notAllowed"], Errors(await ReadJson(response), "valuation"));
        }
    }

    [Fact]
    public async Task AStoredPrice_CanBeRemoved_AndTheHistoryShowsIt()
    {
        var (seed, _, admin) = await Master();
        using var client = admin;
        var (id, etag) = await Create(admin, CommissionBody(seed, buyingPrice: 2m, sellingPrice: 3.5m));

        var response = await Put(admin, id, etag, CommissionBody(seed));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadJson(response);
        Assert.Equal(JsonValueKind.Null, Kind(updated, "buyingPrice"));
        Assert.Equal(JsonValueKind.Null, Kind(updated, "sellingPrice"));
        var changes = (await _api.History(admin, id)).EnumerateArray().First().GetProperty("changes").EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal(3.5m, changes["sellingPrice"].GetProperty("old").GetDecimal());
        Assert.Equal(JsonValueKind.Null, changes["sellingPrice"].GetProperty("new").ValueKind);
        Assert.Equal(2m, changes["buyingPrice"].GetProperty("old").GetDecimal());
    }

    [Fact]
    public async Task NoCustomerDiscount_OfTheSubcategory_AppliesToTheArticle()
    {
        var (seed, _, admin) = await Master();
        using var client = admin;
        var excluded = await PosTestData.SeedCommissionCategoryAsync(_factory, seed.AccountId, noCustomerDiscount: true);

        var response = await admin.PostAsJsonAsync(Url, With(CommissionBody(seed), ("categoryId", excluded.ToString())));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False((await ReadJson(response)).GetProperty("customerDiscountEligible").GetBoolean());
    }
}
