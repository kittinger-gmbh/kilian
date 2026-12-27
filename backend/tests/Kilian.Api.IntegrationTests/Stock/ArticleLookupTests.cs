using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// <c>GET /api/articles/lookup</c> (User story 2, research R10): EAN matches in every accepted form, other vendors' EANs, article number
/// and name search, the vendor filter, deactivated articles, the 20-match cap and the 3-character minimum, stock per location, and the input rules.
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
        var (article, _, _) = await _api.CreateArticle(admin, seed, null, ean);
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
        var (article, _, _) = await _api.CreateArticle(admin, seed, null, ean);

        var body = await Lookup(admin, $"input={ean}&vendorId={seed.VendorId}");

        Assert.Equal("ean", body.GetProperty("kind").GetString());
        Assert.Equal(article, body.GetProperty("match").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Mode_Text_SearchesAValidEanAsText_NeverAsEan()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var word = "Adventskranz" + Guid.NewGuid().ToString("N")[..10];
        var (article, _, _) = await _api.CreateArticle(admin, seed, $"{word} gruen", ean);

        var byEan = await Lookup(admin, $"input={ean}&vendorId={seed.VendorId}");
        var byText = await Lookup(admin, $"input={ean}&mode=text&vendorId={seed.VendorId}");
        var byName = await Lookup(admin, $"input={word}&mode=text&vendorId={seed.VendorId}");

        Assert.Equal("ean", byEan.GetProperty("kind").GetString());
        Assert.Equal("text", byText.GetProperty("kind").GetString());
        Assert.True(Absent(byText, "match"));
        Assert.Empty(byText.GetProperty("matches").EnumerateArray());
        Assert.Equal("text", byName.GetProperty("kind").GetString());
        Assert.Equal(article, Assert.Single(byName.GetProperty("matches").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Mode_Text_WithAWrongCheckDigit_IsSearchedAsText_NotInvalidEan()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var wrong = WrongCheckDigit(ArticleApi.NewEan());

        var body = await Lookup(admin, $"input={wrong}&mode=text&vendorId={seed.VendorId}");

        Assert.Equal("text", body.GetProperty("kind").GetString());
        Assert.Equal(0, body.GetProperty("matchCount").GetInt32());
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("AUTO")]
    [InlineData("exact")]
    public async Task Mode_OtherThanAutoOrText_IsRefused(string mode)
    {
        using var admin = _api.Admin();

        var response = await admin.GetAsync($"{LookupUrl}?input=Kerze&mode={mode}");

        if (mode == "auto")
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return;
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "mode"));
    }

    [Fact]
    public async Task Upc12_IsFoundAsTheEan13WithALeadingZero()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = Ean13("0" + "3" + Interlocked.Increment(ref _body).ToString("D10"));
        var (article, _, _) = await _api.CreateArticle(admin, seed, null, ean);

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
        var (article, _, _) = await _api.CreateArticle(admin, other, null, ean);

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

    /// <summary>The same number with its check digit changed: a valid-looking EAN that fails the GS1 check.</summary>
    private static string WrongCheckDigit(string ean) => ean[..^1] + (ean[^1] == '0' ? '1' : '0');

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(13)]
    public async Task WrongCheckDigit_IsInvalidEan(int length)
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var input = length switch
        {
            8 => WrongCheckDigit(Ean8(NextEan8Body())),
            12 => WrongCheckDigit(Ean13("0" + "3" + Interlocked.Increment(ref _body).ToString("D10")))[1..],
            _ => WrongCheckDigit(ArticleApi.NewEan()),
        };

        var body = await Lookup(admin, $"input={input}&vendorId={seed.VendorId}");

        Assert.Equal("invalidEan", body.GetProperty("kind").GetString());
        Assert.True(Absent(body, "match"));
        Assert.True(Absent(body, "otherVendor"));
        Assert.True(Absent(body, "matches"));
    }

    [Fact]
    public async Task WrongCheckDigit_WithSpacesAndHyphens_IsInvalidEan()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var wrong = WrongCheckDigit(ArticleApi.NewEan());

        foreach (var input in new[] { $"{wrong[..4]} {wrong[4..8]} {wrong[8..]}", $"{wrong[..6]}-{wrong[6..]}" })
        {
            var body = await Lookup(admin, $"input={Uri.EscapeDataString(input)}&vendorId={seed.VendorId}");

            Assert.Equal("invalidEan", body.GetProperty("kind").GetString());
        }
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("123456789")]
    [InlineData("1234567890123456")]
    public async Task OtherLengths_AreSearchedAsText(string input)
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);

        var body = await Lookup(admin, $"input={input}&vendorId={seed.VendorId}");

        Assert.Equal("text", body.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task ManufacturerNumber_Contains_IgnoringCapitalisation_AndIsInTheResponse()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        // The letters keep the code from being read as an EAN (8 random hex digits are sometimes all numbers).
        var code = "QZ" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var article = await _api.CreateArticleWithManufacturerNumber(admin, seed, UniqueName("Kerze"), $"HX-{code}-9");

        var body = await Lookup(admin, $"input={code.ToLowerInvariant()}&vendorId={seed.VendorId}");

        Assert.Equal("text", body.GetProperty("kind").GetString());
        var matches = body.GetProperty("matches").EnumerateArray().ToArray();
        Assert.Equal(article, Assert.Single(matches).GetProperty("id").GetGuid());
        Assert.Equal($"HX-{code}-9", matches[0].GetProperty("manufacturerNumber").GetString());
        Assert.False(matches[0].TryGetProperty("articleNumber", out _));
    }

    [Fact]
    public async Task ManufacturerNumber_OrName_BothMatch_ExactManufacturerNumberFirst_ThenByName()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var code = "K" + Guid.NewGuid().ToString("N")[..8];
        var byName = await _api.CreateArticleWithManufacturerNumber(admin, seed, $"A {code} Name", null);
        var contains = await _api.CreateArticleWithManufacturerNumber(admin, seed, UniqueName("Zeta"), $"{code}-X");
        var exact = await _api.CreateArticleWithManufacturerNumber(admin, seed, UniqueName("Zulu"), code.ToLowerInvariant());

        var body = await Lookup(admin, $"input={code}&vendorId={seed.VendorId}");

        var ids = body.GetProperty("matches").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(new[] { exact, byName, contains }, ids);
        Assert.Equal(3, body.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task ManufacturerNumberOfAnotherVendor_IsNotAMatch_AndThereIsNoOtherVendorHint()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var other = await _api.Articles.SeedMasterData(admin);
        var code = "M" + Guid.NewGuid().ToString("N")[..8];
        await _api.CreateArticleWithManufacturerNumber(admin, other, UniqueName("Kerze"), code);

        var body = await Lookup(admin, $"input={code}&vendorId={seed.VendorId}");

        Assert.Empty(body.GetProperty("matches").EnumerateArray());
        Assert.Equal(0, body.GetProperty("matchCount").GetInt32());
        Assert.True(Absent(body, "otherVendor"));
    }

    [Fact]
    public async Task ArticleNumberIsNotSearched_AndNotInTheResponse()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed, "Kerze ohne Ziffern");
        var number = await _api.Scalar<int>("SELECT ArticleNumber FROM Articles WHERE Id = @id", ("@id", article));

        var body = await Lookup(admin, $"input={number:D3}&vendorId={seed.VendorId}");

        Assert.DoesNotContain(body.GetProperty("matches").EnumerateArray(), m => m.GetProperty("id").GetGuid() == article);
        var all = await Lookup(admin, $"input={Uri.EscapeDataString("Kerze")}&vendorId={seed.VendorId}");
        Assert.False(all.GetProperty("matches")[0].TryGetProperty("articleNumber", out _));
    }

    [Fact]
    public async Task Name_ContainsIgnoringCapitalisation()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed, $"Zauberstab {Guid.NewGuid():N}");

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
        var (mine, _, _) = await _api.CreateArticle(admin, seed, $"{word} gross");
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
        var (article, etag, _) = await _api.CreateArticle(admin, seed, $"{word} rot");
        var deactivated = await admin.SendAsync(Json(HttpMethod.Put, $"{ArticlesUrl}/{article}/active", new System.Text.Json.Nodes.JsonObject { ["isActive"] = false }, etag));
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var body = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        var match = body.GetProperty("matches")[0];
        Assert.Equal(article, match.GetProperty("id").GetGuid());
        Assert.False(match.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task MoreThanTwentyMatches_AreCappedAndCounted()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var word = "Massenware" + Guid.NewGuid().ToString("N")[..10];
        for (var i = 0; i < 21; i++)
        {
            await _api.CreateArticle(admin, seed, $"{word} {i}");
        }

        var body = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        Assert.Equal(20, body.GetProperty("matches").GetArrayLength());
        Assert.Equal(21, body.GetProperty("matchCount").GetInt32());
    }

    [Theory]
    [InlineData("ab", "auto")]
    [InlineData("  ab  ", "auto")]
    [InlineData("12", "auto")]
    [InlineData("ab", "text")]
    [InlineData(" a ", "text")]
    public async Task TextInputOfFewerThanThreeCharacters_IsTooShort(string input, string mode)
    {
        using var admin = _api.Admin();

        var response = await admin.GetAsync($"{LookupUrl}?input={Uri.EscapeDataString(input)}&mode={mode}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooShort"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "input"));
    }

    [Fact]
    public async Task ThreeCharacters_AreEnough_AndEanInputIsUnaffected()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        await _api.CreateArticle(admin, seed, null, ean);

        var text = await admin.GetAsync($"{LookupUrl}?input=abc");
        var byEan = await admin.GetAsync($"{LookupUrl}?input={ean}");
        var invalid = await admin.GetAsync($"{LookupUrl}?input={ean[..12]}0&vendorId={seed.VendorId}");

        Assert.Equal(HttpStatusCode.OK, text.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byEan.StatusCode);
        Assert.Equal("ean", (await ArticleApi.ReadJson(byEan)).GetProperty("kind").GetString());
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
    }

    /// <summary>Feature 010 (research R9): a lookup answers the selling price (VK brutto) so a scan at the register needs one request.</summary>
    [Fact]
    public async Task LookupArticle_CarriesTheSellingPrice_ByEanAndByText()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var word = "Kerzenhalter" + Guid.NewGuid().ToString("N")[..10];
        var (article, _, _) = await _api.CreateArticle(admin, seed, word, ean);

        var byEan = await Lookup(admin, $"input={ean}&vendorId={seed.VendorId}");
        var byText = await Lookup(admin, $"input={word}&vendorId={seed.VendorId}");

        Assert.Equal(10m, byEan.GetProperty("match").GetProperty("sellingPrice").GetDecimal());
        var match = Assert.Single(byText.GetProperty("matches").EnumerateArray(), m => m.GetProperty("id").GetGuid() == article);
        Assert.Equal(10m, match.GetProperty("sellingPrice").GetDecimal());
    }

    /// <summary>Feature 017 (FR-027): the till asks for a price only for a commission article, so the lookup says which one is.</summary>
    [Fact]
    public async Task LookupArticle_MarksCommissionArticles_ByEanAndByText()
    {
        using var admin = _api.Admin();
        var commission = await _api.Articles.SeedCommissionMasterData(admin);
        var normal = await _api.Articles.SeedMasterData(admin);
        var word = "Kommissionskarte" + Guid.NewGuid().ToString("N")[..10];
        var commissionEan = ArticleApi.NewEan();
        var normalEan = ArticleApi.NewEan();
        var body = ArticleApi.CommissionBody(commission, $"{word} frei");
        body["eans"] = new System.Text.Json.Nodes.JsonArray(commissionEan);
        var created = await admin.PostAsJsonAsync(ArticlesUrl, body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await _api.CreateArticle(admin, normal, $"{word} normal", normalEan);

        var free = (await Lookup(admin, $"input={commissionEan}")).GetProperty("match");
        var priced = (await Lookup(admin, $"input={normalEan}")).GetProperty("match");
        var matches = (await Lookup(admin, $"input={word}")).GetProperty("matches").EnumerateArray().ToArray();

        Assert.True(free.GetProperty("isCommission").GetBoolean());
        Assert.True(Absent(free, "sellingPrice"));
        Assert.False(priced.GetProperty("isCommission").GetBoolean());
        Assert.Equal([true, false], matches.Select(m => m.GetProperty("isCommission").GetBoolean()));
    }

    [Fact]
    public async Task LocationId_AddsTheStockAtThatLocation()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (shelf, _) = await _api.CreateLocation(admin);
        var (cellar, _) = await _api.CreateLocation(admin);
        var word = "Teelicht" + Guid.NewGuid().ToString("N")[..10];
        var (article, _, _) = await _api.CreateArticle(admin, seed, $"{word} weiss");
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
