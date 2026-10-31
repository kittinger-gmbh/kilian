using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// <c>PUT /api/articles/{id}</c> (US4; data-model.md, research R3, R5, R7, R8, contracts/openapi.yaml <c>updateArticle</c>). The body is the
/// article's complete state (the same shape as create); the status is not part of it. Permission matrix: <see cref="ArticleAuthorizationTests"/>.
/// </summary>
public sealed class UpdateArticleTests : IClassFixture<KilianFactory>
{
    private const string AdminName = "Test Person";

    private readonly ArticleApi _api;

    // xUnit creates one instance per test, so each test gets its own EANs (see ArticleApi.NewEan).
    private readonly string EanA = NewEan();
    private readonly string EanB = NewEan();
    private readonly string EanC = NewEan();

    public UpdateArticleTests(KilianFactory factory) => _api = new ArticleApi(factory);

    private HttpClient Admin() => _api.Admin();

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, JsonObject body, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, body.ToJsonString()));

    /// <summary>The body of a full replacement with the given name and EAN list; vendor, category and prices as <see cref="Body"/> sets them.</summary>
    private static JsonObject Full(ArticleApi.Seed seed, string name, params string[] eans) =>
        Body(seed, name, new JsonObject { ["eans"] = EanArray(eans) });

    private static JsonArray EanArray(params string[] eans) => new(eans.Select(ean => (JsonNode?)JsonValue.Create(ean)).ToArray());

    private async Task<(string Name, decimal Buying, decimal Selling, bool IsActive)> Row(Guid id)
    {
        await using var connection = new SqlConnection(_api.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, BuyingPrice, SellingPrice, IsActive FROM Articles WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetDecimal(1), reader.GetDecimal(2), reader.GetBoolean(3));
    }

    /// <summary>The EANs stored for the article, in ascending order.</summary>
    private async Task<string[]> Eans(Guid id)
    {
        await using var connection = new SqlConnection(_api.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Ean FROM ArticleEans WHERE ArticleId = @id ORDER BY Ean";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        var eans = new List<string>();
        while (await reader.ReadAsync())
        {
            eans.Add(reader.GetString(0));
        }

        return eans.ToArray();
    }

    private Task<int> HistoryCount(Guid id) =>
        _api.Scalar<int>("SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = @type AND EntityId = @id", ("@type", ArticleType), ("@id", id));

    [Fact]
    public async Task Update_ReplacesTheAttributesAndTheEanList_Returns200WithNewETag()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed, "Alt");
        var newName = UniqueName("Neu");

        var response = await Put(admin, id, Body(seed, newName, new JsonObject
        {
            ["buyingPrice"] = 2.5m,
            ["sellingPrice"] = 7.5m,
            ["eans"] = EanArray(EanA),
        }), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(id, json.GetProperty("id").GetGuid());
        Assert.Equal(newName, json.GetProperty("name").GetString());
        Assert.Equal(2.5m, json.GetProperty("buyingPrice").GetDecimal());
        Assert.Equal(7.5m, json.GetProperty("sellingPrice").GetDecimal());
        Assert.Equal(new[] { EanA }, json.GetProperty("eans").EnumerateArray().Select(e => e.GetProperty("ean").GetString()!).ToArray());
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        Assert.Equal(response.Headers.ETag!.Tag, json.GetProperty("etag").GetString());
        Assert.Equal((newName, 2.5m, 7.5m, true), await Row(id));
        Assert.Equal(new[] { EanA }, await Eans(id));
    }

    [Fact]
    public async Task Update_EanList_ReplacesTheSet_AndFreesTheRemovedEans()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var first = await Put(admin, id, Full(seed, name, EanA, EanC), etag);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var second = await Put(admin, id, Full(seed, name, EanB), first.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(new[] { EanB }, await Eans(id));
        // EanA and EanC are no longer on any article, so another article may take them.
        var other = await admin.PostAsJsonAsync(Url, Body(seed, UniqueName("Anderer"), new JsonObject { ["eans"] = EanArray(EanA, EanC) }));
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task Update_UnchangedDeactivatedVendorAndCategory_AreKept_ChangedOnesMustBeActive()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);
        var vendorOff = await admin.SendAsync(Request(HttpMethod.Put, $"/api/vendors/{seed.VendorId}/active", seed.VendorETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, vendorOff.StatusCode);

        // The vendor and the category are unchanged, so their deactivation does not block the save.
        var renamed = await Put(admin, id, Full(seed, UniqueName("Umbenannt")), etag);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var renamedTag = renamed.Headers.ETag!.Tag;

        // A changed vendor must be active; this one is not.
        var other = await _api.SeedMasterData(admin);
        var otherOff = await admin.SendAsync(Request(HttpMethod.Put, $"/api/vendors/{other.VendorId}/active", other.VendorETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, otherOff.StatusCode);
        var vendorChange = await Put(admin, id, Body(seed, name, new JsonObject { ["vendorId"] = other.VendorId.ToString() }), renamedTag);
        Assert.Equal(HttpStatusCode.Conflict, vendorChange.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(vendorChange), "vendorId"));

        // A changed category must be an active leaf: a deactivated leaf and a parent (which has subcategories) are refused.
        var leaf = await new CategoryApi(_api.Factory).CreateCategory(admin, seed.AccountId, seed.ParentId);
        var leafOff = await admin.SendAsync(Request(HttpMethod.Put, $"{CategoryApi.Url}/{leaf.Id}/active", leaf.ETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, leafOff.StatusCode);
        var inactiveLeaf = await Put(admin, id, Body(seed, name, new JsonObject { ["categoryId"] = leaf.Id.ToString() }), renamedTag);
        Assert.Equal(HttpStatusCode.Conflict, inactiveLeaf.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(inactiveLeaf), "categoryId"));
        var parent = await Put(admin, id, Body(seed, name, new JsonObject { ["categoryId"] = seed.ParentId.ToString() }), renamedTag);
        Assert.Equal(HttpStatusCode.Conflict, parent.StatusCode);
        Assert.Equal(["notLeaf"], Errors(await ReadJson(parent), "categoryId"));

        // The created entry and the one Changed entry of the rename; the refused requests wrote nothing.
        Assert.Equal(2, await HistoryCount(id));
    }

    [Fact]
    public async Task Update_NoChange_Returns200_WithTheSameETag_AndNoHistoryEntry()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var response = await Put(admin, id, Body(seed, $"  {name} "), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        Assert.Equal(etag, (await ReadJson(response)).GetProperty("etag").GetString());
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Update_OnlyAnEanChanges_StillBumpsTheETag()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var response = await Put(admin, id, Full(seed, name, EanA), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        var history = await _api.History(admin, id);
        Assert.Equal(["Changed", "Created"], ArticleApi.Events(history));
        Assert.Equal(["ean"], history[0].GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public async Task Update_WritesOneChangedEntry_ListingEveryChangedField()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed, "Alt");
        var newName = UniqueName("Neu");

        var response = await Put(admin, id, Body(seed, newName, new JsonObject
        {
            ["buyingPrice"] = 2.5m,
            ["sellingPrice"] = 7.5m,
            ["eans"] = EanArray(EanA),
        }), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var history = await _api.History(admin, id);
        Assert.Equal(["Changed", "Created"], ArticleApi.Events(history));
        var changed = history[0];
        Assert.Equal(AdminName, changed.GetProperty("by").GetString());
        var changes = changed.GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["name", "buyingPrice", "sellingPrice", "ean"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal("Alt", changes[0].GetProperty("old").GetString());
        Assert.Equal(newName, changes[0].GetProperty("new").GetString());
        Assert.Equal(3.98m, changes[1].GetProperty("old").GetDecimal());
        Assert.Equal(2.5m, changes[1].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.Null, changes[3].GetProperty("old").ValueKind);
        Assert.Equal(EanA, changes[3].GetProperty("new").GetProperty("ean").GetString());
        Assert.False(changes[3].GetProperty("new").GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public async Task Update_EanOfAnotherArticle_Returns409_EanAssigned_AndSavesNothing()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ownerName = UniqueName("Besitzer");
        var owner = await admin.PostAsJsonAsync(Url, Body(seed, ownerName, new JsonObject { ["eans"] = EanArray(EanA) }));
        Assert.Equal(HttpStatusCode.Created, owner.StatusCode);
        var ownerJson = await ReadJson(owner);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var response = await Put(admin, id, Full(seed, name, EanA), etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("eanAssigned", problem.GetProperty("code").GetString());
        Assert.Equal(EanA, problem.GetProperty("ean").GetString());
        var article = problem.GetProperty("article");
        Assert.Equal(ownerJson.GetProperty("id").GetGuid(), article.GetProperty("id").GetGuid());
        Assert.Equal(ownerJson.GetProperty("articleNumber").GetInt32(), article.GetProperty("articleNumber").GetInt32());
        Assert.Equal(ownerName, article.GetProperty("name").GetString());
        Assert.Empty(await Eans(id));
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Update_GenerateCustomEan_AddsOneCustomEan_AndTheHistoryMarksIt()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var response = await Put(admin, id, Body(seed, name, new JsonObject { ["generateCustomEan"] = true }), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var custom = Assert.Single((await ReadJson(response)).GetProperty("eans").EnumerateArray().ToArray());
        Assert.True(custom.GetProperty("isCustom").GetBoolean());
        Assert.Equal(13, custom.GetProperty("ean").GetString()!.Length);
        Assert.StartsWith("2100000", custom.GetProperty("ean").GetString());
        var history = await _api.History(admin, id);
        var change = history[0].GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "ean");
        Assert.Equal(custom.GetProperty("ean").GetString(), change.GetProperty("new").GetProperty("ean").GetString());
        Assert.True(change.GetProperty("new").GetProperty("isCustom").GetBoolean());
    }

    [Theory]
    [InlineData("name", "required", "\"\"")]
    [InlineData("name", "invalidCharacters", "\"a\\u0001b\"")]
    [InlineData("vendorId", "required", null)]
    [InlineData("categoryId", "required", "\"not-a-guid\"")]
    [InlineData("buyingPrice", "outOfRange", "0")]
    [InlineData("buyingPrice", "tooManyDecimals", "3.985")]
    [InlineData("sellingPrice", "outOfRange", "100000")]
    [InlineData("sellingPrice", "required", null)]
    public async Task Update_WithAFieldError_Returns400WithTheCode_AndSavesNothing(string field, string code, string? value)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);
        var body = Body(seed, name);
        if (value is null)
        {
            body.Remove(field);
        }
        else
        {
            body[field] = JsonNode.Parse(value);
        }

        var response = await Put(admin, id, body, etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), field));
        Assert.Equal((name, 3.98m, 10m, true), await Row(id));
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Update_InvalidEan_Returns400PerEntry_AndTooManyEansAsAWhole()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var invalid = await Put(admin, id, Full(seed, name, "12345", EanA, EanA), etag);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await ReadJson(invalid);
        Assert.Equal(["invalidLength"], Errors(problem, "eans[0]"));
        Assert.Equal(["duplicateInList"], Errors(problem, "eans[2]"));
        Assert.Empty(await Eans(id));
    }

    [Fact]
    public async Task Update_NameOf201Characters_Returns400TooLong()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed, UniqueName("Kerze"));

        var response = await Put(admin, id, Body(seed, new string('a', 201)), etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "name"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task Update_WithoutUsableIfMatch_Returns428_AndSavesNothing(string? ifMatch)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, _) = await _api.CreateArticle(admin, seed, name);

        var response = await Put(admin, id, Body(seed, UniqueName("Ohne")), ifMatch);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.Equal((name, 3.98m, 10m, true), await Row(id));
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Update_UnknownId_Returns404_BeforeTheETagIsChecked()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var body = Body(seed, UniqueName("Geist"));

        Assert.Equal(HttpStatusCode.NotFound, (await Put(admin, Guid.NewGuid(), body, "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(admin, Guid.NewGuid(), body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(admin, Guid.NewGuid(), body, "*")).StatusCode);
    }

    [Fact]
    public async Task Update_WithStaleETag_Returns412_AndNothingChanges()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);
        var first = await Put(admin, id, Body(seed, name, new JsonObject { ["sellingPrice"] = 12m }), etag);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var historyAfterFirst = await HistoryCount(id);

        var stale = await Put(admin, id, Body(seed, UniqueName("Veraltet"), new JsonObject { ["sellingPrice"] = 99m }), etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal((name, 3.98m, 12m, true), await Row(id));
        Assert.Equal(historyAfterFirst, await HistoryCount(id));
    }

    [Fact]
    public async Task Update_BodyOver16KB_Returns413_AndWrongContentTypeReturns415()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);
        var big = Body(seed, name);
        big["notes"] = new string('x', 17 * 1024);
        var wrongType = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}")
        {
            Content = Json(Body(seed, name).ToJsonString(), "text/plain"),
        };
        wrongType.Headers.TryAddWithoutValidation("If-Match", etag);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put(admin, id, big, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await admin.SendAsync(wrongType)).StatusCode);
        Assert.Equal((name, 3.98m, 10m, true), await Row(id));
    }
}
