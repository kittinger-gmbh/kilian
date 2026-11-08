using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// The manual mode of the count (US3, contracts/openapi.yaml <c>lookupInventoryArticle</c> and <c>createInventoryEntry</c>, research R6):
/// the article lookup of the count dialog, the entry validation, the idempotent save, the adjusted flag, "Bewertung merken" with its
/// article ETag, and the revaluation of the open runs when a default valuation changes (also through <c>updateArticle</c>).
/// The clock stands on <see cref="KilianFactory.FixedNow"/>.
/// </summary>
public sealed class ManualEntryTests : IClassFixture<KilianFactory>
{
    private const string RefusalHeader = "X-Kilian-Refusal";

    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public ManualEntryTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private async Task<Guid> NewLocation(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    private async Task<ArticleApi.Seed> Seed(HttpClient admin) => await _api.Stock.Articles.SeedMasterData(admin);

    /// <summary>An article of a fresh vendor with buying price 3.98 and one EAN; returns its id, its EAN and its name.</summary>
    private async Task<(Guid Id, string Ean, string Name, ArticleApi.Seed Seed)> NewArticle(HttpClient admin)
    {
        var seed = await Seed(admin);
        var ean = ArticleApi.NewEan();
        var (id, _, name) = await _api.Stock.CreateArticle(admin, seed, null, ean);
        return (id, ean, name, seed);
    }

    private static JsonObject EntryBody(Guid id, Guid articleId, string quantity, string valuation, bool? rememberValuation = null, string? articleEtag = null)
    {
        var body = new JsonObject
        {
            ["id"] = id.ToString(),
            ["articleId"] = articleId.ToString(),
            ["quantity"] = JsonNode.Parse(quantity),
            ["valuation"] = JsonNode.Parse(valuation),
        };
        if (rememberValuation is { } remember)
        {
            body["rememberValuation"] = remember;
        }

        if (articleEtag is not null)
        {
            body["articleEtag"] = articleEtag;
        }

        return body;
    }

    private Task<HttpResponseMessage> PostEntry(HttpClient client, Guid runId, JsonObject body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{runId}/entries", body));

    private Task<HttpResponseMessage> Lookup(HttpClient client, Guid runId, string query) =>
        client.GetAsync($"{InventoryApi.RunsUrl}/{runId}/lookup?{query}");

    private async Task<string> ArticleEtag(HttpClient admin, Guid articleId)
    {
        var response = await admin.GetAsync($"{ArticleApi.Url}/{articleId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private Task<decimal> StoredValuation(Guid articleId) =>
        _api.Stock.Scalar<decimal>("SELECT Valuation FROM Articles WHERE Id = @id", ("@id", articleId));

    private Task<int> HasNoStoredValuation(Guid articleId) =>
        _api.Stock.Scalar<int>("SELECT COUNT(*) FROM Articles WHERE Id = @id AND Valuation IS NULL", ("@id", articleId));

    private Task<decimal> EntryValuation(Guid entryId) =>
        _api.Stock.Scalar<decimal>("SELECT Valuation FROM InventoryEntries WHERE Id = @id", ("@id", entryId));

    private Task<bool> EntryAdjusted(Guid entryId) =>
        _api.Stock.Scalar<bool>("SELECT IsValuationAdjusted FROM InventoryEntries WHERE Id = @id", ("@id", entryId));

    /// <summary>A PUT of the article with the given fields, as the article form sends it (the full article, <c>eans</c> included).</summary>
    private static string ArticleJson(ArticleApi.Seed seed, string name, string ean, decimal buyingPrice, decimal? valuation)
    {
        var body = ArticleApi.Body(seed, name, new JsonObject
        {
            ["buyingPrice"] = buyingPrice,
            ["valuation"] = valuation is { } value ? JsonValue.Create(value) : null,
            ["eans"] = new JsonArray(JsonValue.Create(ean)!),
        });
        return body.ToJsonString();
    }

    // ------------------------------------------------------------------ lookup

    [Fact]
    public async Task Lookup_ByEan_ReturnsTheArticle_WithItsDefaultValuationAndBasis()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await Lookup(admin, run.Id, $"ean={article.Ean}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(article.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(article.Name, body.GetProperty("name").GetString());
        Assert.Equal(3.98m, body.GetProperty("buyingPrice").GetDecimal());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("valuation").ValueKind);
        Assert.Equal(3.98m, body.GetProperty("defaultValuation").GetDecimal());
        Assert.Equal("buyingPrice", body.GetProperty("valueBasis").GetString());
        Assert.Equal(2.5m, body.GetProperty("vendor").GetProperty("calculationFactor").GetDecimal());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("etag").GetString()));
    }

    [Fact]
    public async Task Lookup_ByArticleId_ReturnsTheStoredValuation_AsTheDefault()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        await _api.SetArticleValuation(article.Id, 2.5m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await Lookup(admin, run.Id, $"articleId={article.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(2.5m, body.GetProperty("valuation").GetDecimal());
        Assert.Equal(2.5m, body.GetProperty("defaultValuation").GetDecimal());
        Assert.Equal("valuation", body.GetProperty("valueBasis").GetString());
    }

    [Fact]
    public async Task Lookup_WithBothOrNeitherKey_IsBadRequest()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var both = await Lookup(admin, run.Id, $"ean={article.Ean}&articleId={article.Id}");
        var neither = await Lookup(admin, run.Id, string.Empty);

        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, neither.StatusCode);
    }

    [Fact]
    public async Task Lookup_UnknownEan_IsUnprocessable_NoArticle()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await Lookup(admin, run.Id, $"ean={ArticleApi.NewEan()}");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("noArticle", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    [Fact]
    public async Task Lookup_NotAnEan_IsUnprocessable_InvalidEan()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await Lookup(admin, run.Id, "ean=abc-123");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("invalidEan", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    // ------------------------------------------------------------------ create: validation and idempotence

    [Theory]
    [InlineData("0", "1.00", "quantity", "notPositive")]
    [InlineData("100000", "1.00", "quantity", "outOfRange")]
    [InlineData("1.2345", "1.00", "quantity", "tooManyDecimals")]
    [InlineData("1", "-0.01", "valuation", "outOfRange")]
    [InlineData("1", "100000", "valuation", "outOfRange")]
    [InlineData("1", "1.001", "valuation", "tooManyDecimals")]
    public async Task Create_InvalidQuantityOrValuation_IsBadRequest_WithFieldCodes(string quantity, string valuation, string field, string code)
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await PostEntry(admin, run.Id, EntryBody(Guid.CreateVersion7(), article.Id, quantity, valuation));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], InventoryApi.Errors(await InventoryApi.ReadJson(response), field));
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Create_MaximumQuantityAndValuation_AreAccepted()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await PostEntry(admin, run.Id, EntryBody(Guid.CreateVersion7(), article.Id, "99999.999", "99999.99"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(99999.999m, body.GetProperty("quantity").GetDecimal());
        Assert.Equal(99999.99m, body.GetProperty("valuation").GetDecimal());
    }

    [Fact]
    public async Task Create_ZeroValuation_IsAccepted()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await PostEntry(admin, run.Id, EntryBody(Guid.CreateVersion7(), article.Id, "2", "0"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True((await InventoryApi.ReadJson(response)).GetProperty("isValuationAdjusted").GetBoolean());
    }

    [Fact]
    public async Task Create_RepeatedId_IsOk_WithTheStoredEntry_AndOneRow()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entryId = Guid.CreateVersion7();

        var first = await PostEntry(admin, run.Id, EntryBody(entryId, article.Id, "3", "3.98"));
        _factory.Time.Advance(TimeSpan.FromSeconds(5));
        var retry = await PostEntry(admin, run.Id, EntryBody(entryId, article.Id, "7", "1.00"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(first.Headers.ETag!.Tag, retry.Headers.ETag!.Tag);
        var retryBody = await InventoryApi.ReadJson(retry);
        Assert.Equal(3m, retryBody.GetProperty("quantity").GetDecimal());
        Assert.Equal(3.98m, retryBody.GetProperty("valuation").GetDecimal());
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    // ------------------------------------------------------------------ create: adjusted flag

    [Fact]
    public async Task Create_ValuationOtherThanTheDefault_WithoutRemembering_IsAdjusted()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entryId = Guid.CreateVersion7();

        var response = await PostEntry(admin, run.Id, EntryBody(entryId, article.Id, "1", "1.50", rememberValuation: false));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True((await InventoryApi.ReadJson(response)).GetProperty("isValuationAdjusted").GetBoolean());
        Assert.True(await EntryAdjusted(entryId));
    }

    [Fact]
    public async Task Create_ValuationEqualToTheDefault_IsNotAdjusted()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entryId = Guid.CreateVersion7();

        var response = await PostEntry(admin, run.Id, EntryBody(entryId, article.Id, "1", "3.98"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False((await InventoryApi.ReadJson(response)).GetProperty("isValuationAdjusted").GetBoolean());
        Assert.False(await EntryAdjusted(entryId));
    }

    // ------------------------------------------------------------------ create: remember valuation

    [Fact]
    public async Task Remember_WithoutArticleEtag_IsBadRequest_Required()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await PostEntry(admin, run.Id, EntryBody(Guid.CreateVersion7(), article.Id, "1", "2.50", rememberValuation: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], InventoryApi.Errors(await InventoryApi.ReadJson(response), "articleEtag"));
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Remember_WithAStaleArticleEtag_IsPreconditionFailed_WithTheCurrentArticle_AndTheRefusalHeader()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var staleEtag = await ArticleEtag(admin, article.Id);
        var renamed = await admin.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{article.Id}", staleEtag,
            ArticleJson(article.Seed, article.Name + " neu", article.Ean, 3.98m, null)));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var response = await PostEntry(admin, run.Id, EntryBody(Guid.CreateVersion7(), article.Id, "1", "2.50", true, staleEtag));

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("articleChanged", response.Headers.GetValues(RefusalHeader).Single());
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(article.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(article.Name + " neu", body.GetProperty("name").GetString());
        Assert.Equal(0, await _api.EntryCount(run.Id));
        Assert.Equal(1, await HasNoStoredValuation(article.Id));
    }

    [Fact]
    public async Task Remember_WithTheCurrentArticleEtag_UpdatesTheArticle_WritesHistory_AndRevaluesOnlyNonAdjustedOpenEntries()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var openRun = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var closedRun = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        var plain = Guid.CreateVersion7();
        var adjusted = Guid.CreateVersion7();
        var inClosed = Guid.CreateVersion7();
        var saved = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await PostEntry(admin, openRun.Id, EntryBody(plain, article.Id, "1", "3.98"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostEntry(admin, openRun.Id, EntryBody(adjusted, article.Id, "1", "1.00"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostEntry(admin, closedRun.Id, EntryBody(inClosed, article.Id, "1", "3.98"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closedRun.Id, closedRun.ETag)).StatusCode);
        var etag = await ArticleEtag(admin, article.Id);

        var response = await PostEntry(admin, openRun.Id, EntryBody(saved, article.Id, "1", "2.50", true, etag));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(1, body.GetProperty("revaluedCount").GetInt32());
        Assert.False(body.GetProperty("isValuationAdjusted").GetBoolean());
        Assert.Equal(2.5m, await StoredValuation(article.Id));
        Assert.Equal(2.5m, await EntryValuation(plain));
        Assert.Equal(1.00m, await EntryValuation(adjusted));
        Assert.True(await EntryAdjusted(adjusted));
        Assert.Equal(3.98m, await EntryValuation(inClosed));
        var history = await _api.Stock.Articles.History(admin, article.Id);
        Assert.Contains(history.EnumerateArray(), e => StockApi.Changes(e).Any(c =>
            c.GetProperty("field").GetString() == "valuation" && c.GetProperty("old").ValueKind == JsonValueKind.Null && c.GetProperty("new").GetDecimal() == 2.5m));
    }

    // ------------------------------------------------------------------ article update revalues

    [Fact]
    public async Task UpdateArticle_ChangedValuation_RevaluesTheOpenNonAdjustedEntries()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var plain = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await PostEntry(admin, run.Id, EntryBody(plain, article.Id, "1", "3.98"))).StatusCode);
        var etag = await ArticleEtag(admin, article.Id);

        var response = await admin.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{article.Id}", etag,
            ArticleJson(article.Seed, article.Name, article.Ean, 3.98m, 2.5m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2.5m, await StoredValuation(article.Id));
        Assert.Equal(2.5m, await EntryValuation(plain));
    }

    [Fact]
    public async Task UpdateArticle_ChangedBuyingPrice_WhileTheValuationIsNull_RevaluesTheOpenNonAdjustedEntries()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var plain = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await PostEntry(admin, run.Id, EntryBody(plain, article.Id, "1", "3.98"))).StatusCode);
        var etag = await ArticleEtag(admin, article.Id);

        var response = await admin.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{article.Id}", etag,
            ArticleJson(article.Seed, article.Name, article.Ean, 4.50m, null)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(4.50m, await EntryValuation(plain));
    }

    [Fact]
    public async Task UpdateArticle_ChangedBuyingPrice_WithAStoredValuation_RevaluesNothing()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        await _api.SetArticleValuation(article.Id, 2.5m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var plain = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Created, (await PostEntry(admin, run.Id, EntryBody(plain, article.Id, "1", "2.50"))).StatusCode);
        var etag = await ArticleEtag(admin, article.Id);

        var response = await admin.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{article.Id}", etag,
            ArticleJson(article.Seed, article.Name, article.Ean, 4.50m, 2.5m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2.50m, await EntryValuation(plain));
    }
}
