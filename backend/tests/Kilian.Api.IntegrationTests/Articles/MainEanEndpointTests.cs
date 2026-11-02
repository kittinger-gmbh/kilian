using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// The main EAN of an article (feature 006, data-model.md "Main EAN rule" and "History"): the rule on create and on update, the
/// <c>mainEan</c> validation, the <c>isMain</c> flag of the details response, and the <c>mainEan</c> history line. Each test uses EANs of
/// its own (see <see cref="NewEan"/>), because all tests of this class share one database.
/// </summary>
public sealed class MainEanEndpointTests : IClassFixture<KilianFactory>
{
    private readonly ArticleApi _api;

    public MainEanEndpointTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _api.Admin();

    private static JsonArray EanArray(params string[] eans) => new(eans.Select(ean => (JsonNode?)JsonValue.Create(ean)).ToArray());

    /// <summary>The body of a create or a full replacement: <see cref="Body"/> with the EAN list and, when given, <c>mainEan</c>.</summary>
    private static JsonObject Full(Seed seed, string[] eans, string? mainEan = null)
    {
        // The name is fixed per seed so that a replacement does not also change the name (and with it the history entry).
        var body = Body(seed, $"Artikel {seed.VendorId}", new JsonObject { ["eans"] = EanArray(eans) });
        if (mainEan is not null)
        {
            body["mainEan"] = mainEan;
        }

        return body;
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, JsonObject body, string ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, body.ToJsonString()));

    /// <summary>Creates an article with the given body as Admin and returns its id and ETag.</summary>
    private static async Task<(Guid Id, string ETag)> Create(HttpClient admin, JsonObject body)
    {
        var response = await admin.PostAsJsonAsync(Url, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static async Task<JsonElement> Details(HttpClient admin, Guid id)
    {
        var response = await admin.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    /// <summary>The EAN strings of the details response, in its order.</summary>
    private static string[] EanValues(JsonElement details) =>
        details.GetProperty("eans").EnumerateArray().Select(e => e.GetProperty("ean").GetString()!).ToArray();

    /// <summary>The EANs the details response flags as <c>isMain</c>.</summary>
    private static string[] MainValues(JsonElement details) =>
        details.GetProperty("eans").EnumerateArray()
            .Where(e => e.GetProperty("isMain").GetBoolean())
            .Select(e => e.GetProperty("ean").GetString()!)
            .ToArray();

    /// <summary>The EANs flagged <c>IsMain</c> in the database: exactly one for an article with EANs, none otherwise.</summary>
    private async Task<string[]> MainRows(Guid id)
    {
        await using var connection = new SqlConnection(_api.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Ean FROM ArticleEans WHERE ArticleId = @id AND IsMain = 1";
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

    /// <summary>The changes of one history entry; entry 0 is the newest.</summary>
    private static JsonElement[] Changes(JsonElement history, int entry) =>
        history[entry].GetProperty("changes").EnumerateArray().ToArray();

    private static string[] Fields(JsonElement[] changes) => changes.Select(c => c.GetProperty("field").GetString()!).ToArray();

    /// <summary>The <c>mainEan</c> lines of one history entry.</summary>
    private static JsonElement[] MainLines(JsonElement history, int entry) =>
        Changes(history, entry).Where(c => c.GetProperty("field").GetString() == "mainEan").ToArray();

    [Fact]
    public async Task Create_WithOneEan_MakesItTheMainEan()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ean = NewEan();

        var (id, _) = await Create(admin, Full(seed, [ean]));

        var details = await Details(admin, id);
        Assert.Equal([ean], MainValues(details));
        Assert.Equal([ean], await MainRows(id));
    }

    [Fact]
    public async Task Create_WithTwoEans_MakesTheFirstInRequestOrderMain()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var second = NewEan();

        // The later-created EAN comes first in the request, so the request order and the value order differ.
        var (id, _) = await Create(admin, Full(seed, [second, first]));

        var details = await Details(admin, id);
        Assert.Equal([second], MainValues(details));
        Assert.Equal([second], await MainRows(id));
    }

    [Fact]
    public async Task Create_WithMainEanInTheList_MakesTheRequestedOneMain()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var second = NewEan();

        var (id, _) = await Create(admin, Full(seed, [first, second], mainEan: second));

        Assert.Equal([second], MainValues(await Details(admin, id)));
        Assert.Equal([second], await MainRows(id));
    }

    [Fact]
    public async Task Create_WithMainEanNotInTheList_Returns400NotInList_AndSavesNothing()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.PostAsJsonAsync(Url, Full(seed, [NewEan()], mainEan: NewEan()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notInList"], Errors(await ReadJson(response), "mainEan"));
        Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
        Assert.Equal(0, await _api.HistoryCountOfVendor(seed.VendorId));
    }

    [Fact]
    public async Task Create_WithEans_RecordsTheMainEanAsOldNullAndNewTheEan()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var second = NewEan();

        var (id, _) = await Create(admin, Full(seed, [first, second]));

        var history = await _api.History(admin, id);
        Assert.Equal(["Created"], ArticleApi.Events(history));
        var line = Assert.Single(MainLines(history, 0));
        Assert.Equal(JsonValueKind.Null, line.GetProperty("old").ValueKind);
        Assert.Equal(first, line.GetProperty("new").GetString());
    }

    [Fact]
    public async Task AddingAnEan_KeepsTheMainEan()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [first]));

        var response = await Put(admin, id, Full(seed, [first, NewEan()]), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await Details(admin, id);
        Assert.Equal(2, EanValues(details).Length);
        Assert.Equal([first], MainValues(details));
        Assert.Equal([first], await MainRows(id));
    }

    [Fact]
    public async Task SwitchingTheMainEan_WithoutAnEanChange_WritesOnlyTheMainEanLine()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var second = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [first, second]));

        var response = await Put(admin, id, Full(seed, [first, second], mainEan: second), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([second], await MainRows(id));
        var history = await _api.History(admin, id);
        Assert.Equal(["Changed", "Created"], ArticleApi.Events(history));
        Assert.Equal(["mainEan"], Fields(Changes(history, 0)));
        var line = MainLines(history, 0)[0];
        Assert.Equal(first, line.GetProperty("old").GetString());
        Assert.Equal(second, line.GetProperty("new").GetString());
    }

    [Fact]
    public async Task SwitchingTheMainEan_WithAnEanChange_WritesTheMainEanLineAfterTheEanChanges()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var second = NewEan();
        var third = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [first, second]));

        var response = await Put(admin, id, Full(seed, [second, third], mainEan: third), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([third], await MainRows(id));
        Assert.Equal([third], MainValues(await Details(admin, id)));
        var history = await _api.History(admin, id);
        // The removed and the added EAN come first, the main EAN line last, all in the same entry.
        Assert.Equal(["ean", "ean", "mainEan"], Fields(Changes(history, 0)));
        var line = Assert.Single(MainLines(history, 0));
        Assert.Equal(first, line.GetProperty("old").GetString());
        Assert.Equal(third, line.GetProperty("new").GetString());
    }

    [Fact]
    public async Task RemovingTheMainEan_PicksTheEarliestAddedOfTheRemaining()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var second = NewEan();
        var third = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [first, second, third]));

        var response = await Put(admin, id, Full(seed, [second, third]), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([second], await MainRows(id));
        var history = await _api.History(admin, id);
        Assert.Equal(["ean", "mainEan"], Fields(Changes(history, 0)));
        var line = Assert.Single(MainLines(history, 0));
        Assert.Equal(first, line.GetProperty("old").GetString());
        Assert.Equal(second, line.GetProperty("new").GetString());
    }

    [Fact]
    public async Task RemovingTheLastEan_LeavesNoMainEan_AndWritesMainEanToNull()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var only = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [only]));

        var response = await Put(admin, id, Full(seed, []), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(MainValues(await Details(admin, id)));
        Assert.Empty(await MainRows(id));
        var history = await _api.History(admin, id);
        var line = Assert.Single(MainLines(history, 0));
        Assert.Equal(only, line.GetProperty("old").GetString());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("new").ValueKind);
    }

    [Fact]
    public async Task FirstEanOnAnArticleWithoutEans_BecomesTheMainEan()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await Create(admin, Full(seed, []));
        var ean = NewEan();

        var response = await Put(admin, id, Full(seed, [ean]), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([ean], MainValues(await Details(admin, id)));
        Assert.Equal([ean], await MainRows(id));
        var history = await _api.History(admin, id);
        Assert.Equal(["ean", "mainEan"], Fields(Changes(history, 0)));
        var line = Assert.Single(MainLines(history, 0));
        Assert.Equal(JsonValueKind.Null, line.GetProperty("old").ValueKind);
        Assert.Equal(ean, line.GetProperty("new").GetString());
    }

    [Fact]
    public async Task Update_MainEanNotInTheList_Returns400NotInList_AndChangesNothing()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var kept = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [kept]));

        var response = await Put(admin, id, Full(seed, [NewEan()], mainEan: kept), etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notInList"], Errors(await ReadJson(response), "mainEan"));
        var details = await Details(admin, id);
        Assert.Equal([kept], EanValues(details));
        Assert.Equal([kept], MainValues(details));
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Delete_WritesNoMainEanLine()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var (id, etag) = await Create(admin, Full(seed, [NewEan(), NewEan()]));

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", etag));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var history = await _api.History(admin, id);
        Assert.Equal(["Deleted", "Created"], ArticleApi.Events(history));
        Assert.Empty(MainLines(history, 0));
    }

    [Fact]
    public async Task Details_ListTheMainEanFirst_ThenByAddedOrder()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        // Created in this order, so the values ascend: first < second < third. The request lists third first, which makes it the main EAN.
        var first = NewEan();
        var second = NewEan();
        var third = NewEan();
        var (id, etag) = await Create(admin, Full(seed, [third, first, second]));

        Assert.Equal([third, first, second], EanValues(await Details(admin, id)));

        var response = await Put(admin, id, Full(seed, [third, first, second], mainEan: second), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await Details(admin, id);
        Assert.Equal([second], MainValues(details));
        Assert.Equal([second, third, first], EanValues(details));
    }

    [Fact]
    public async Task Update_WithAStaleETag_Returns412_AndKeepsTheMainEan()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = NewEan();
        var (id, staleTag) = await Create(admin, Full(seed, [first]));
        var fresh = await Put(admin, id, Full(seed, [first, NewEan()]), staleTag);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);

        var stale = await Put(admin, id, Full(seed, [NewEan()], mainEan: null), staleTag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var details = await Details(admin, id);
        Assert.Equal(2, EanValues(details).Length);
        Assert.Equal([first], MainValues(details));
    }
}
