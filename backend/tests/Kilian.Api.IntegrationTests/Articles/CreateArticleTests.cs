using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>POST /api/articles, GET /api/articles/{id} and its history (US1; data-model.md, contracts/openapi.yaml, research R8).</summary>
public sealed class CreateArticleTests : IClassFixture<KilianFactory>
{
    private const string AdminName = "Test Person";

    private readonly ArticleApi _api;

    public CreateArticleTests(KilianFactory factory) => _api = new ArticleApi(factory);

    private HttpClient Admin() => _api.Admin();

    /// <summary>A raw body string, so that a test can send JSON the typed client would not produce.</summary>
    private static StringContent Raw(string json, string mediaType = "application/json") => Json(json, mediaType);

    [Fact]
    public async Task Create_Returns201WithLocationETagAndDetails()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Stumpenkerze rot");

        var response = await admin.PostAsJsonAsync(Url, Body(seed, name));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var article = await ReadJson(response);
        var id = article.GetProperty("id").GetGuid();
        Assert.True(article.GetProperty("articleNumber").GetInt32() > 0);
        Assert.Equal(name, article.GetProperty("name").GetString());
        Assert.Equal(seed.VendorId, article.GetProperty("vendor").GetProperty("id").GetGuid());
        Assert.StartsWith("Dekowelt", article.GetProperty("vendor").GetProperty("name").GetString());
        Assert.True(article.GetProperty("vendor").GetProperty("isActive").GetBoolean());
        Assert.Equal(seed.CategoryId, article.GetProperty("category").GetProperty("id").GetGuid());
        Assert.Contains(" | ", article.GetProperty("category").GetProperty("displayName").GetString());
        Assert.True(article.GetProperty("category").GetProperty("isActive").GetBoolean());
        Assert.Equal(3.98m, article.GetProperty("buyingPrice").GetDecimal());
        Assert.Equal(10m, article.GetProperty("sellingPrice").GetDecimal());
        Assert.True(article.GetProperty("isActive").GetBoolean());
        Assert.Empty(article.GetProperty("eans").EnumerateArray());
        Assert.True(article.GetProperty("created").GetProperty("at").GetDateTimeOffset() > DateTimeOffset.MinValue);
        Assert.Equal(AdminName, article.GetProperty("created").GetProperty("by").GetString());
        Assert.Equal(AdminName, article.GetProperty("lastChanged").GetProperty("by").GetString());

        var etag = response.Headers.ETag;
        Assert.NotNull(etag);
        Assert.False(etag.IsWeak);
        Assert.Matches("^\"[0-9A-F]{16}\"$", etag.Tag);
        Assert.Equal(etag.Tag, article.GetProperty("etag").GetString());
        Assert.NotNull(response.Headers.Location);
        Assert.EndsWith($"/api/articles/{id}", response.Headers.Location.ToString());
    }

    [Fact]
    public async Task Create_ArticleNumbersAscend()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var first = await admin.PostAsJsonAsync(Url, Body(seed));
        var second = await admin.PostAsJsonAsync(Url, Body(seed));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        Assert.True((await ReadJson(second)).GetProperty("articleNumber").GetInt32() > (await ReadJson(first)).GetProperty("articleNumber").GetInt32());
    }

    [Fact]
    public async Task Create_ByUser_StampsTheUserAsTheActor()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        using var user = _api.Factory.CreateClientAs(Caller.User);

        var response = await user.PostAsJsonAsync(Url, Body(seed));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var article = await ReadJson(response);
        Assert.False(string.IsNullOrEmpty(article.GetProperty("created").GetProperty("by").GetString()));
        Assert.False(string.IsNullOrEmpty(article.GetProperty("lastChanged").GetProperty("by").GetString()));
    }

    [Fact]
    public async Task Create_WithoutAnyField_Returns400WithEveryRequiredCode()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsync(Url, Raw("{}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["required"], Errors(problem, "name"));
        Assert.Equal(["required"], Errors(problem, "vendorId"));
        Assert.Equal(["required"], Errors(problem, "categoryId"));
        Assert.Equal(["required"], Errors(problem, "buyingPrice"));
        Assert.Equal(["required"], Errors(problem, "sellingPrice"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    /// <summary>Each field error code of the contract, one request each. A <c>null</c> value removes the property.</summary>
    [Theory]
    [InlineData("name", "required", "\"\"")]
    [InlineData("name", "required", "\"   \"")]
    [InlineData("name", "required", "5")]
    [InlineData("name", "invalidCharacters", "\"a\\u0001b\"")]
    [InlineData("vendorId", "required", null)]
    [InlineData("vendorId", "required", "\"not-a-guid\"")]
    [InlineData("categoryId", "required", null)]
    [InlineData("buyingPrice", "required", null)]
    [InlineData("buyingPrice", "required", "\"3,98\"")]
    [InlineData("buyingPrice", "outOfRange", "0")]
    [InlineData("buyingPrice", "outOfRange", "-0.01")]
    [InlineData("buyingPrice", "outOfRange", "100000")]
    [InlineData("buyingPrice", "outOfRange", "1e30")]
    [InlineData("buyingPrice", "tooManyDecimals", "3.985")]
    [InlineData("sellingPrice", "required", null)]
    [InlineData("sellingPrice", "outOfRange", "0")]
    [InlineData("sellingPrice", "outOfRange", "100000")]
    [InlineData("sellingPrice", "tooManyDecimals", "9.999")]
    public async Task Create_WithAFieldError_Returns400WithTheCode_AndSavesNothing(string field, string code, string? value)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var body = Body(seed);
        if (value is null)
        {
            body.Remove(field);
        }
        else
        {
            body[field] = JsonNode.Parse(value);
        }

        var response = await admin.PostAsync(Url, Raw(body.ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), field));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
        Assert.Equal(0, await _api.HistoryCountOfVendor(seed.VendorId));
    }

    [Fact]
    public async Task Create_NameOf201Characters_Returns400TooLong()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, Body(seed, new string('a', 201)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_VendorNotFound_Returns409()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var body = Body(seed, overrides: new JsonObject { ["vendorId"] = Guid.NewGuid().ToString() });

        var response = await admin.PostAsJsonAsync(Url, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "vendorId"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_VendorDeactivated_Returns409Inactive()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var off = await admin.SendAsync(Request(HttpMethod.Put, $"/api/vendors/{seed.VendorId}/active", seed.VendorETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var response = await admin.PostAsJsonAsync(Url, Body(seed));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "vendorId"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_CategoryNotFound_Returns409()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var body = Body(seed, overrides: new JsonObject { ["categoryId"] = Guid.NewGuid().ToString() });

        var response = await admin.PostAsJsonAsync(Url, body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "categoryId"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_CategoryDeactivated_Returns409Inactive()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{CategoryApi.Url}/{seed.CategoryId}/active", seed.CategoryETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var response = await admin.PostAsJsonAsync(Url, Body(seed));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "categoryId"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_CategoryWithSubcategories_Returns409NotLeaf()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, Body(seed, overrides: new JsonObject { ["categoryId"] = seed.ParentId.ToString() }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notLeaf"], Errors(await ReadJson(response), "categoryId"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_WithWrongContentType_Returns415()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsync(Url, Raw(Body(seed).ToJsonString(), "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_BodyOver16KB_Returns413()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var body = Body(seed);
        body["notes"] = new string('x', 17 * 1024);

        var response = await admin.PostAsync(Url, Raw(body.ToJsonString()));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task Create_InvalidJsonOrNoObject_Returns400InvalidBody(string json)
    {
        using var admin = Admin();

        var response = await admin.PostAsync(Url, Raw(json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidBody"], Errors(await ReadJson(response), ""));
    }

    [Fact]
    public async Task Create_WritesOneCreatedHistoryEntry_NewestFirst()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, _) = await _api.CreateArticle(admin, seed);

        var history = await _api.History(admin, id);

        Assert.Equal(["Created"], ArticleApi.Events(history));
        var entry = history[0];
        Assert.Equal(AdminName, entry.GetProperty("by").GetString());
        Assert.Equal(
            ["name", "vendor", "category", "buyingPrice", "sellingPrice", "isActive"],
            entry.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public async Task Get_UnknownId_Returns404()
    {
        using var admin = Admin();

        var response = await admin.GetAsync($"{Url}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_Known_ReturnsDetailsWithEmptyEansAndETag()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);

        var response = await admin.GetAsync($"{Url}/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        var article = await ReadJson(response);
        Assert.Equal(id, article.GetProperty("id").GetGuid());
        Assert.Empty(article.GetProperty("eans").EnumerateArray());
    }
}
