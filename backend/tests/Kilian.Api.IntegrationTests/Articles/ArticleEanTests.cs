using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Articles;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// EANs on create (US2; research R3 and R5, data-model.md): normalisation, the field and list errors, the one-article-per-EAN rule, the
/// custom EAN sequence and its history. Each test uses EANs of its own (see <see cref="NewEan"/> and <see cref="NewCustom"/>), because all
/// tests of this class share one database.
/// </summary>
public sealed class ArticleEanTests : IClassFixture<KilianFactory>
{
    private static int _ean;
    private static int _custom;

    private readonly ArticleApi _api;

    public ArticleEanTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _api.Admin();

    /// <summary>A valid EAN-13 of the prefix 9, unique per test run; never custom.</summary>
    private static string NewEan()
    {
        var body = "9" + Interlocked.Increment(ref _ean).ToString("D11");
        return body + CheckDigit(body);
    }

    /// <summary>A valid custom EAN from the number range 70001 upwards, unique per test run. The sequence stays far below that range.</summary>
    private static string NewCustom() => Ean.BuildCustom(70000 + Interlocked.Increment(ref _custom));

    /// <summary>The GS1 check digit of the digits without it, computed here and not with the production code.</summary>
    private static int CheckDigit(string body)
    {
        var sum = 0;
        for (var i = 0; i < body.Length; i++)
        {
            sum += (body[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        }

        return (10 - sum % 10) % 10;
    }

    /// <summary>The same EAN with a hyphen after the fourth digit, as a user might type it.</summary>
    private static string Hyphenate(string ean) => ean[..4] + "-" + ean[4..];

    /// <summary>The number of a custom EAN: the five digits after the prefix.</summary>
    private static int SequenceNumber(string customEan) => int.Parse(customEan.Substring(7, 5));

    /// <summary>The request body of <c>POST /api/articles</c> with the given EAN list and, optionally, <c>generateCustomEan: true</c>.</summary>
    private static JsonObject BodyWithEans(Seed seed, IEnumerable<string> eans, bool generate = false)
    {
        var body = Body(seed);
        body["eans"] = new JsonArray(eans.Select(ean => (JsonNode?)JsonValue.Create(ean)).ToArray());
        if (generate)
        {
            body["generateCustomEan"] = true;
        }

        return body;
    }

    /// <summary>The EAN strings of an article in the response order.</summary>
    private static string[] EanValues(JsonElement article) =>
        article.GetProperty("eans").EnumerateArray().Select(e => e.GetProperty("ean").GetString()!).ToArray();

    private async Task<int> EanRows(Guid articleId) =>
        await _api.Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE ArticleId = @id", ("@id", articleId));

    private async Task Run(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_api.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Creates an article with the given body as Admin and returns the response's article.</summary>
    private static async Task<JsonElement> CreatedArticle(HttpClient admin, JsonObject body)
    {
        var response = await admin.PostAsJsonAsync(Url, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadJson(response);
    }

    [Fact]
    public async Task Create_WithEans_StoresNormalised_AndReturnsMainFirstThenInAddedOrder()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var custom = NewCustom();

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, ["96385074", "4006-3813 33931", "036000291452", custom]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var article = await ReadJson(response);
        var id = article.GetProperty("id").GetGuid();
        // The first listed EAN becomes the main EAN and comes first; the others follow in the order they were added (list order).
        string[] expected = ["96385074", "4006381333931", "0036000291452", custom];
        Assert.Equal(expected, EanValues(article));
        var eans = article.GetProperty("eans").EnumerateArray().ToArray();
        Assert.True(eans[0].GetProperty("isMain").GetBoolean());
        Assert.All(eans.Skip(1), e => Assert.False(e.GetProperty("isMain").GetBoolean()));
        Assert.True(eans[3].GetProperty("isCustom").GetBoolean());
        Assert.All(eans.Take(3), e => Assert.False(e.GetProperty("isCustom").GetBoolean()));

        var details = await ReadJson(await admin.GetAsync($"{Url}/{id}"));
        Assert.Equal(expected, EanValues(details));
        Assert.Equal(4, await EanRows(id));
    }

    [Fact]
    public async Task Create_WithoutEans_OrWithEmptyList_SavesNoEanRows()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var article = await CreatedArticle(admin, BodyWithEans(seed, []));

        Assert.Empty(article.GetProperty("eans").EnumerateArray());
        Assert.Equal(0, await EanRows(article.GetProperty("id").GetGuid()));
    }

    [Theory]
    [InlineData("40063813339A1", "invalidFormat")]
    [InlineData("12345", "invalidLength")]
    [InlineData("4006381333932", "invalidCheckDigit")]
    public async Task Create_InvalidEan_Returns400OnItsIndex_AndSavesNothing(string ean, string code)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [ean]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "eans[0]"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
        Assert.Equal(0, await _api.HistoryCountOfVendor(seed.VendorId));
    }

    [Theory]
    [InlineData("12345", "invalidLength")]
    [InlineData("4006381333932", "invalidCheckDigit")]
    public async Task Create_InvalidEanAfterAValidOne_ReportsTheIndexOfTheInvalidEntry(string ean, string code)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [NewEan(), ean]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal([code], Errors(problem, "eans[1]"));
        Assert.False(problem.GetProperty("errors").TryGetProperty("eans[0]", out _));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_EanTypedTwiceInTheList_Returns400DuplicateInListOnTheLaterEntry()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ean = NewEan();

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [ean, Hyphenate(ean)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["duplicateInList"], Errors(await ReadJson(response), "eans[1]"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_TwentyOneEans_Returns400TooMany()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, Enumerable.Range(0, 21).Select(_ => NewEan())));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooMany"], Errors(await ReadJson(response), "eans"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_TwentyEans_IsAccepted()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var article = await CreatedArticle(admin, BodyWithEans(seed, Enumerable.Range(0, 20).Select(_ => NewEan())));

        Assert.Equal(20, article.GetProperty("eans").GetArrayLength());
    }

    [Fact]
    public async Task Create_TwoCustomEans_Returns400CustomLimit()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [NewCustom(), NewCustom()]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["customLimit"], Errors(await ReadJson(response), "eans"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_GenerateCustomEanWithACustomEanInTheList_Returns400CustomLimit()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [NewCustom()], generate: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["customLimit"], Errors(await ReadJson(response), "eans"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_EanOfAnotherArticle_Returns409EanAssignedWithTheOwner_AndSavesNothing()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ean = NewEan();
        var owner = await CreatedArticle(admin, BodyWithEans(seed, [ean]));
        var ownerId = owner.GetProperty("id").GetGuid();

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [Hyphenate(ean)]));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("eanAssigned", problem.GetProperty("code").GetString());
        Assert.Equal(ean, problem.GetProperty("ean").GetString());
        var article = problem.GetProperty("article");
        Assert.Equal(ownerId, article.GetProperty("id").GetGuid());
        Assert.False(article.TryGetProperty("articleNumber", out _));
        Assert.Equal(owner.GetProperty("name").GetString(), article.GetProperty("name").GetString());
        Assert.Equal(1, await _api.ArticleCount(seed.VendorId));
        Assert.Equal(1, await EanRows(ownerId));
    }

    [Fact]
    public async Task Create_GenerateCustomEan_AssignsOneValidCustomEan_AndRecordsItInTheHistory()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, BodyWithEans(seed, [], generate: true));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var article = await ReadJson(response);
        var id = article.GetProperty("id").GetGuid();
        var eans = article.GetProperty("eans").EnumerateArray().ToArray();
        Assert.Single(eans);
        var custom = eans[0].GetProperty("ean").GetString()!;
        Assert.Equal(13, custom.Length);
        Assert.StartsWith("2100000", custom);
        Assert.Equal(CheckDigit(custom[..12]), custom[12] - '0');
        Assert.True(eans[0].GetProperty("isCustom").GetBoolean());

        var history = await _api.History(admin, id);
        var eanChange = history[0].GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "ean");
        Assert.Equal(JsonValueKind.Null, eanChange.GetProperty("old").ValueKind);
        Assert.Equal(custom, eanChange.GetProperty("new").GetProperty("ean").GetString());
        Assert.True(eanChange.GetProperty("new").GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public async Task Create_GenerateCustomEan_WithAnotherEan_ReturnsTheListedEanFirstAsMain_AndTheCustomEanLast()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ean = NewEan();

        var article = await CreatedArticle(admin, BodyWithEans(seed, [ean], generate: true));

        var values = EanValues(article);
        Assert.Equal(2, values.Length);
        Assert.Equal(ean, values[0]);
        Assert.StartsWith("2100000", values[1]);
        var eans = article.GetProperty("eans").EnumerateArray().ToArray();
        Assert.True(eans[0].GetProperty("isMain").GetBoolean());
        Assert.False(eans[1].GetProperty("isMain").GetBoolean());
    }

    [Fact]
    public async Task Create_HandEnteredCustomEqualToTheNextSequenceValue_IsSkippedByTheGenerator()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        // The next value of the sequence is 50000; a user has typed exactly that custom EAN on another article.
        await Run("ALTER SEQUENCE CustomEanNumbers RESTART WITH 50000");
        var handEntered = Ean.BuildCustom(50000);
        await CreatedArticle(admin, BodyWithEans(seed, [handEntered]));

        var article = await CreatedArticle(admin, BodyWithEans(seed, [], generate: true));

        Assert.Equal([Ean.BuildCustom(50001)], EanValues(article));
    }

    [Fact]
    public async Task Generate_AfterTheGeneratedEanIsRemoved_TheSequenceNeverRepeatsANumber()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = await CreatedArticle(admin, BodyWithEans(seed, [], generate: true));
        var firstEan = Assert.Single(EanValues(first));
        // Removing an EAN is US4; until then the row is deleted directly.
        await Run("DELETE FROM ArticleEans WHERE Ean = @ean", ("@ean", firstEan));

        var second = await CreatedArticle(admin, BodyWithEans(seed, [], generate: true));

        var secondEan = EanValues(second)[0];
        Assert.NotEqual(firstEan, secondEan);
        Assert.True(SequenceNumber(secondEan) > SequenceNumber(firstEan));
    }

    [Fact]
    public async Task Generate_AfterTheArticleIsDeleted_TheSequenceNeverRepeatsANumber()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = await CreatedArticle(admin, BodyWithEans(seed, [], generate: true));
        var firstId = first.GetProperty("id").GetGuid();
        var firstEan = Assert.Single(EanValues(first));
        // Deleting articles is US4; until then the row is deleted directly, which cascades to its EANs.
        await Run("DELETE FROM Articles WHERE Id = @id", ("@id", firstId));
        Assert.Equal(0, await EanRows(firstId));

        var second = await CreatedArticle(admin, BodyWithEans(seed, [], generate: true));

        var secondEan = EanValues(second)[0];
        Assert.NotEqual(firstEan, secondEan);
        Assert.True(SequenceNumber(secondEan) > SequenceNumber(firstEan));
    }
}

/// <summary>
/// The custom EAN sequence when it is exhausted (research R5). Kept in its own class: exhausting the sequence changes the database
/// for every later test of the class, and each class has a database of its own.
/// </summary>
public sealed class ArticleEanSequenceExhaustionTests : IClassFixture<KilianFactory>
{
    private readonly ArticleApi _api;

    public ArticleEanSequenceExhaustionTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private async Task Run(string sql)
    {
        await using var connection = new SqlConnection(_api.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Generate_WhenTheSequenceIsExhausted_Returns409CustomRangeExhausted_AndSavesNothing()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        // The last number of the sequence is handed out here; the next request finds the sequence exhausted.
        await Run("ALTER SEQUENCE CustomEanNumbers RESTART WITH 99999");
        _ = await _api.Scalar<int>("SELECT NEXT VALUE FOR CustomEanNumbers");
        var body = ArticleApi.Body(seed);
        body["eans"] = new JsonArray();
        body["generateCustomEan"] = true;

        var response = await admin.PostAsJsonAsync(ArticleApi.Url, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ArticleApi.ReadJson(response);
        Assert.Equal("customRangeExhausted", problem.GetProperty("code").GetString());
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
        Assert.Equal(0, await _api.HistoryCountOfVendor(seed.VendorId));
    }
}
