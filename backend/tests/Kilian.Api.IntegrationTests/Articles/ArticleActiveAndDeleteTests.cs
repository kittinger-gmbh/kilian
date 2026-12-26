using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// <c>PUT /api/articles/{id}/active</c> and <c>DELETE /api/articles/{id}</c> (US4; research R7, R8, R9; contracts/openapi.yaml
/// <c>setArticleActive</c>, <c>deleteArticle</c>). Permission matrix: <see cref="ArticleAuthorizationTests"/>.
/// </summary>
public sealed class ArticleActiveAndDeleteTests : IClassFixture<KilianFactory>
{
    private const string AdminName = "Test Person";

    private readonly ArticleApi _api;

    // xUnit creates one instance per test, so each test gets its own EAN (see ArticleApi.NewEan).
    private readonly string Ean = NewEan();

    public ArticleActiveAndDeleteTests(KilianFactory factory) => _api = new ArticleApi(factory);

    private HttpClient Admin() => _api.Admin();

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, string json, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", ifMatch, json));

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", ifMatch));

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

    private Task<int> HistoryCount(Guid id) =>
        _api.Scalar<int>("SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = @type AND EntityId = @id", ("@type", ArticleType), ("@id", id));

    private Task<int> HistoryCountOf(Guid id, byte historyEvent) =>
        _api.Scalar<int>(
            "SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = @type AND EntityId = @id AND [Event] = @event",
            ("@type", ArticleType),
            ("@id", id),
            ("@event", historyEvent));

    private Task<int> ArticleRows(Guid id) => _api.Scalar<int>("SELECT COUNT(*) FROM Articles WHERE Id = @id", ("@id", id));

    private Task<int> EanRows(Guid id) => _api.Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE ArticleId = @id", ("@id", id));

    // ---- PUT /api/articles/{id}/active ----

    [Fact]
    public async Task Deactivate_ThenReactivate_Return200WithNewETag_AndLeaveTheRestUntouched()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var created = await admin.PostAsJsonAsync(Url, Body(seed, name, new JsonObject { ["eans"] = EanArray(Ean) }));
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();
        var etag = created.Headers.ETag!.Tag;

        var off = await SetActive(admin, id, "{\"isActive\":false}", etag);

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var offJson = await ReadJson(off);
        Assert.Equal(id, offJson.GetProperty("id").GetGuid());
        Assert.False(offJson.GetProperty("isActive").GetBoolean());
        Assert.Equal(name, offJson.GetProperty("name").GetString());
        Assert.NotEqual(etag, off.Headers.ETag!.Tag);
        Assert.Equal(off.Headers.ETag!.Tag, offJson.GetProperty("etag").GetString());
        Assert.Equal((name, 3.98m, 10m, false), await Row(id));
        Assert.Single(offJson.GetProperty("eans").EnumerateArray());

        var on = await SetActive(admin, id, "{\"isActive\":true}", off.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await ReadJson(on)).GetProperty("isActive").GetBoolean());
        Assert.Equal((name, 3.98m, 10m, true), await Row(id));
        var history = await _api.History(admin, id);
        Assert.Equal(["Reactivated", "Deactivated", "Created"], ArticleApi.Events(history));
        Assert.Equal(AdminName, history[0].GetProperty("by").GetString());
        var change = history[0].GetProperty("changes").EnumerateArray().Single();
        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.False(change.GetProperty("old").GetBoolean());
        Assert.True(change.GetProperty("new").GetBoolean());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingTheCurrentValue_Returns200WithUnchangedETag_AndNoHistoryEntry(bool current)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);
        if (!current)
        {
            var off = await SetActive(admin, id, "{\"isActive\":false}", etag);
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            etag = off.Headers.ETag!.Tag;
        }

        var historyBefore = await HistoryCount(id);
        var response = await SetActive(admin, id, current ? "{\"isActive\":true}" : "{\"isActive\":false}", etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        Assert.Equal(current, (await ReadJson(response)).GetProperty("isActive").GetBoolean());
        Assert.Equal(historyBefore, await HistoryCount(id));
    }

    [Fact]
    public async Task Deactivate_WritesOneDeactivatedEntry_AndRecordsNoOtherChange()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);

        var response = await SetActive(admin, id, "{\"isActive\":false}", etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await HistoryCountOf(id, 2)); // HistoryEvent.Deactivated
        var history = await _api.History(admin, id);
        Assert.Equal(["Deactivated", "Created"], ArticleApi.Events(history));
        var change = Assert.Single(history[0].GetProperty("changes").EnumerateArray().ToArray());
        Assert.Equal("isActive", change.GetProperty("field").GetString());
    }

    [Fact]
    public async Task Active_IgnoresOtherFieldsInTheBody()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var (id, etag) = await _api.CreateArticle(admin, seed, name);

        var response = await SetActive(admin, id, $"{{\"isActive\":false,\"name\":\"{UniqueName("Fremd")}\",\"sellingPrice\":1}}", etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((name, 3.98m, 10m, false), await Row(id));
    }

    [Fact]
    public async Task Active_MissingIsActive_Returns400Required()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);

        var response = await SetActive(admin, id, "{}", etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "isActive"));
        Assert.True((await Row(id)).IsActive);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task Active_WithoutUsableIfMatch_Returns428_AndSavesNothing(string? ifMatch)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, _) = await _api.CreateArticle(admin, seed);

        var response = await SetActive(admin, id, "{\"isActive\":false}", ifMatch);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.True((await Row(id)).IsActive);
    }

    [Fact]
    public async Task Active_UnknownId_Returns404_BeforeTheETagIsChecked()
    {
        using var admin = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(admin, Guid.NewGuid(), "{\"isActive\":false}", "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(admin, Guid.NewGuid(), "{\"isActive\":false}", null)).StatusCode);
    }

    [Fact]
    public async Task Active_WithStaleETag_Returns412_AndNothingChanges()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(admin, id, "{\"isActive\":false}", etag)).StatusCode);
        var historyBefore = await HistoryCount(id);

        var stale = await SetActive(admin, id, "{\"isActive\":true}", etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.False((await Row(id)).IsActive);
        Assert.Equal(historyBefore, await HistoryCount(id));
    }

    // ---- DELETE /api/articles/{id} ----

    [Fact]
    public async Task Delete_Returns204_AndTheArticleIsGone()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);

        var response = await Delete(admin, id, etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await ArticleRows(id));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_FreesItsEans_ForAnotherArticle()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var created = await admin.PostAsJsonAsync(Url, Body(seed, null, new JsonObject { ["eans"] = EanArray(Ean) }));
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();

        var deleted = await Delete(admin, id, created.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await EanRows(id));

        var another = await admin.PostAsJsonAsync(Url, Body(seed, null, new JsonObject { ["eans"] = EanArray(Ean) }));
        Assert.Equal(HttpStatusCode.Created, another.StatusCode);
    }

    [Fact]
    public async Task Delete_CustomEanNumber_IsNotGeneratedAgain()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = await admin.PostAsJsonAsync(Url, Body(seed, null, new JsonObject { ["generateCustomEan"] = true }));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstJson = await ReadJson(first);
        var firstEan = firstJson.GetProperty("eans").EnumerateArray().Single().GetProperty("ean").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent,
            (await Delete(admin, firstJson.GetProperty("id").GetGuid(), first.Headers.ETag!.Tag)).StatusCode);

        var second = await admin.PostAsJsonAsync(Url, Body(seed, null, new JsonObject { ["generateCustomEan"] = true }));

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondEan = (await ReadJson(second)).GetProperty("eans").EnumerateArray().Single().GetProperty("ean").GetString()!;
        Assert.StartsWith("2100000", secondEan);
        Assert.NotEqual(firstEan, secondEan);
    }

    [Fact]
    public async Task Delete_WritesADeletedEntry_AndTheHistoryRemainsReadable()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName("Kerze");
        var created = await admin.PostAsJsonAsync(Url, Body(seed, name, new JsonObject { ["eans"] = EanArray(Ean) }));
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();

        var response = await Delete(admin, id, created.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, await HistoryCountOf(id, 4)); // HistoryEvent.Deleted
        var history = await _api.History(admin, id);
        Assert.Equal(["Deleted", "Created"], ArticleApi.Events(history));
        var changes = history[0].GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["name", "vendor", "category", "buyingPrice", "sellingPrice", "isActive", "ean"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
        Assert.Equal(name, changes[0].GetProperty("old").GetString());
        Assert.Equal(Ean, changes[6].GetProperty("old").GetProperty("ean").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task Delete_WithoutUsableIfMatch_Returns428_AndDeletesNothing(string? ifMatch)
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, _) = await _api.CreateArticle(admin, seed);

        Assert.Equal((HttpStatusCode)428, (await Delete(admin, id, ifMatch)).StatusCode);
        Assert.Equal(1, await ArticleRows(id));
    }

    [Fact]
    public async Task Delete_UnknownId_Returns404()
    {
        using var admin = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(admin, Guid.NewGuid(), "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(admin, Guid.NewGuid(), null)).StatusCode);
    }

    [Fact]
    public async Task Delete_WithStaleETag_Returns412_AndDeletesNothing()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await _api.CreateArticle(admin, seed);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(admin, id, "{\"isActive\":false}", etag)).StatusCode);

        var stale = await Delete(admin, id, etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(1, await ArticleRows(id));
        Assert.Equal(0, await HistoryCountOf(id, 4));
    }

    // ---- sold articles (feature 017, FR-013) ----

    private async Task<HttpResponseMessage> DeleteCurrent(HttpClient admin, Guid id)
    {
        var current = await admin.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        return await Delete(admin, id, current.Headers.ETag!.Tag);
    }

    private async Task AssertRefusedForMovements(HttpResponseMessage response, Guid id, int movements)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasStockMovements", problem.GetProperty("code").GetString());
        Assert.Equal(movements, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await ArticleRows(id));
    }

    [Fact]
    public async Task Delete_OfASoldCommissionArticle_Is409HasStockMovements()
    {
        var sales = new SaleApi(_api.Factory);
        var register = await SaleApi.SeedRegisterAsync(_api.Factory);
        var article = await SaleApi.SeedCommissionArticleAsync(_api.Factory);
        var sale = await sales.SellAsync(register.RegisterId, SaleApi.Line(article, 1m, 3m), SaleApi.Line(article, 1m, 4m));
        using var admin = Admin();

        await AssertRefusedForMovements(await DeleteCurrent(admin, article), article, 1);

        await sales.CancelAsync(register.RegisterId, sale);
        await AssertRefusedForMovements(await DeleteCurrent(admin, article), article, 2);
    }

    [Fact]
    public async Task Delete_OfAnArticleSoldAndReturnedInOneSale_Is409HasStockMovements()
    {
        // The summed count is 0: the movement has its line but the ledger no row.
        var sales = new SaleApi(_api.Factory);
        var register = await SaleApi.SeedRegisterAsync(_api.Factory);
        var article = await SaleApi.SeedCommissionArticleAsync(_api.Factory);
        await sales.SellAsync(register.RegisterId, SaleApi.Line(article, 1m, 3m), SaleApi.Line(article, -1m, 3m));
        using var admin = Admin();

        await AssertRefusedForMovements(await DeleteCurrent(admin, article), article, 1);
    }

    [Fact]
    public async Task Delete_OfASoldNormalArticle_CountsEachMovementOnce()
    {
        var sales = new SaleApi(_api.Factory);
        var register = await SaleApi.SeedRegisterAsync(_api.Factory);
        using var admin = Admin();
        var (article, _) = await _api.CreateArticle(admin, await _api.SeedMasterData(admin));
        await sales.SellAsync(register.RegisterId, SaleApi.Line(article, 2m, 10m));

        await AssertRefusedForMovements(await DeleteCurrent(admin, article), article, 1);
    }

    [Fact]
    public async Task Delete_OfAnUnsoldCommissionArticle_Returns204()
    {
        var article = await SaleApi.SeedCommissionArticleAsync(_api.Factory);
        using var admin = Admin();

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteCurrent(admin, article)).StatusCode);
    }
}
