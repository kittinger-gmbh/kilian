using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// <c>GET /api/articles/lookup</c> (User story 2, research R10): EAN matches in every accepted form, other vendors' EANs, article number
/// and name search, the vendor filter, deactivated articles, the 50-match cap, stock per location, and the input rules.
/// </summary>
public sealed class ArticleLookupTests : IClassFixture<KilianFactory>
{
    private static int _body;

    private readonly StockApi _api;

    public ArticleLookupTests(KilianFactory factory) => _api = new StockApi(factory);

    /// <summary>The next 7-digit body of an EAN-8, unique across this class (EANs are primary keys).</summary>
    private static string NextEan8Body() => "9" + Interlocked.Increment(ref _body).ToString("D6");

    private async Task<JsonElement> Lookup(HttpClient client, string query)
    {
        var response = await client.GetAsync($"{LookupUrl}?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private static bool Absent(JsonElement element, string property) =>
        !element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null;

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Lookup_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _api.As(caller);

        var response = await client.GetAsync($"{LookupUrl}?input=Kerze");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Ean13_IsFoundInEveryTypedForm()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, null, ean);
        var spaced = $"{ean[..4]} {ean[4..8]} {ean[8..]}";
        var hyphenated = $"{ean[..6]}-{ean[6..]}";

        foreach (var input in new[] { ean, spaced, hyphenated })
        {
            var body = await Lookup(admin, $"input={Uri.EscapeDataString(input)}&vendorId={seed.VendorId}");

            Assert.Equal("ean", body.GetProperty("kind").GetString());
            Assert.Equal(article, body.GetProperty("match").GetProperty("id").GetGuid());
            Assert.Contains(ean, body.GetProperty("match").GetProperty("eans").EnumerateArray().Select(e => e.GetString()));
        }
    }

    [Fact]
    public async Task Ean8_IsFound()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = Ean8(NextEan8Body());
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, null, ean);

        var body = await Lookup(admin, $"input={ean}&vendorId={seed.VendorId}");

        Assert.Equal("ean", body.GetProperty("kind").GetString());
        Assert.Equal(article, body.GetProperty("match").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Upc12_IsFoundAsTheEan13WithALeadingZero()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = Ean13("0" + "3" + Interlocked.Increment(ref _body).ToString("D10"));
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, null, ean);

        var body = await Lookup(admin, $"input={ean[1..]}&vendorId={seed.VendorId}");

        Assert.Equal("ean", body.GetProperty("kind").GetString());
        Assert.Equal(article, body.GetProperty("match").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task EanOfAnotherVendor_IsReportedAsOtherVendor()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var other = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var (article, _, _, _) = await _api.CreateArticle(admin, other, null, ean);

        var body = await Lookup(admin, $"input={ean}&vendorId={seed.VendorId}");

        Assert.Equal("ean", body.GetProperty("kind").GetString());
        Assert.True(Absent(body, "match"));
        var found = body.GetProperty("otherVendor");
        Assert.Equal(article, found.GetProperty("id").GetGuid());
        Assert.Equal(other.VendorId, found.GetProperty("vendor").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task UnknownValidEan_IsAnEanWithoutAMatch()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();

        var body = await Lookup(admin, $"input={ean}&vendorId={seed.VendorId}");

        Assert.Equal("ean", body.GetProperty("kind").GetString());
        Assert.True(Absent(body, "match"));
        Assert.True(Absent(body, "otherVendor"));
    }

    [Fact]
    public async Task ThirteenDigitsWithAWrongCheckDigit_AreSearchedAsText()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var wrong = ean[..12] + (ean[12] == '0' ? '1' : '0');

        var body = await Lookup(admin, $"input={wrong}&vendorId={seed.VendorId}");

        Assert.Equal("text", body.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task ArticleNumberIsTheFirstMatch()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (first, number, _, _) = await _api.CreateArticle(admin, seed, UniqueName("Kerze"));
        await _api.CreateArticle(admin, seed, $"Kerze {number}");

        var body = await Lookup(admin, $"input={number}&vendorId={seed.VendorId}");

        Assert.Equal("text", body.GetProperty("kind").GetString());
        var matches = body.GetProperty("matches").EnumerateArray().ToArray();
        Assert.Equal(first, matches[0].GetProperty("id").GetGuid());
        Assert.Equal(number, matches[0].GetProperty("articleNumber").GetInt32());
    }

    [Fact]
    public async Task Name_ContainsIgnoringCapitalisation()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, $"Zauberstab {Guid.NewGuid():N}");

        var body = await Lookup(admin, $"input=ZAUBERSTAB&vendorId={seed.VendorId}");

        Assert.Equal("text", body.GetProperty("kind").GetString());
        Assert.Contains(article, body.GetProperty("matches").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task VendorFilter_RestrictsTheMatches()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var other = await _api.Articles.SeedMasterData(admin);
        var word = "Glocke" + Guid.NewGuid().ToString("N")[..10];
        var (mine, _, _, _) = await _api.CreateArticle(admin, seed, $"{word} gross");
        await _api.CreateArticle(admin, other, $"{word} klein");

        var body = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        Assert.Equal([mine], body.GetProperty("matches").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()));
        Assert.Equal(1, body.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task DeactivatedArticles_AreIncludedAndMarked()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var word = "Schal" + Guid.NewGuid().ToString("N")[..10];
        var (article, _, etag, _) = await _api.CreateArticle(admin, seed, $"{word} rot");
        var deactivated = await admin.SendAsync(Json(HttpMethod.Put, $"{ArticlesUrl}/{article}/active", new System.Text.Json.Nodes.JsonObject { ["isActive"] = false }, etag));
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var body = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        var match = body.GetProperty("matches")[0];
        Assert.Equal(article, match.GetProperty("id").GetGuid());
        Assert.False(match.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task MoreThanFiftyMatches_AreCappedAndCounted()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var word = "Massenware" + Guid.NewGuid().ToString("N")[..10];
        for (var i = 0; i < 51; i++)
        {
            await _api.CreateArticle(admin, seed, $"{word} {i}");
        }

        var body = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        Assert.Equal(50, body.GetProperty("matches").GetArrayLength());
        Assert.Equal(51, body.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task LocationId_AddsTheStockAtThatLocation()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (shelf, _) = await _api.CreateLocation(admin);
        var (cellar, _) = await _api.CreateLocation(admin);
        var word = "Teelicht" + Guid.NewGuid().ToString("N")[..10];
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, $"{word} weiss");
        await _api.InsertFinalizedDelivery(seed.VendorId, article, shelf, 4m);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, cellar, 1m);

        var withLocation = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}&locationId={shelf}");
        var without = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        var match = withLocation.GetProperty("matches")[0];
        Assert.Equal(5m, match.GetProperty("stockTotal").GetDecimal());
        Assert.Equal(4m, match.GetProperty("stockAtLocation").GetDecimal());
        Assert.True(Absent(without.GetProperty("matches")[0], "stockAtLocation"));
    }

    [Fact]
    public async Task InputMissingOrLongerThan200_IsRefused()
    {
        using var admin = _api.Admin();

        var missing = await admin.GetAsync(LookupUrl);
        var tooLong = await admin.GetAsync($"{LookupUrl}?input={new string('a', 201)}");

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(["required"], ArticleApi.Errors(await ArticleApi.ReadJson(missing), "input"));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(["tooLong"], ArticleApi.Errors(await ArticleApi.ReadJson(tooLong), "input"));
    }
}
