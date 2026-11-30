using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.MovementReasons;

/// <summary>
/// <c>/api/movement-reasons</c> (US1; FR-007, FR-008; data-model.md "MovementReason"; research R1, R4, R5).
/// The same rules as the locations apply; the four seeded reasons are fixed.
/// </summary>
public sealed class MovementReasonEndpointsTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/movement-reasons";
    private const byte MovementReasonType = 6; // HistoryEntityType.MovementReason

    private static readonly Guid PurchaseId = Guid.Parse("00000000-0000-7000-8000-000000000001");
    private static readonly Guid SaleId = Guid.Parse("00000000-0000-7000-8000-000000000002");
    private static readonly Guid TransferId = Guid.Parse("00000000-0000-7000-8000-000000000003");
    private static readonly Guid ReversalId = Guid.Parse("00000000-0000-7000-8000-000000000004");
    private static readonly Guid InventoryId = Guid.Parse("00000000-0000-7000-8000-000000000005");

    private readonly KilianFactory _factory;

    public MovementReasonEndpointsTests(KilianFactory factory) => _factory = factory;

    private sealed record Created(Guid Id, string Name, string ETag);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private async Task<Created> CreateReason(HttpClient client, string? name = null)
    {
        name ??= Unique("Grund");
        var response = await client.PostAsJsonAsync(Url, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Created(json.GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Rename(HttpClient client, Guid id, string name, string? ifMatch) =>
        Send(client, HttpMethod.Put, $"{Url}/{id}", ifMatch, Json(JsonSerializer.Serialize(new { name })));

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, bool isActive, string? ifMatch) =>
        Send(client, HttpMethod.Put, $"{Url}/{id}/active", ifMatch, Json($"{{\"isActive\":{(isActive ? "true" : "false")}}}"));

    private async Task<(string Name, bool IsActive)> Row(Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, IsActive FROM MovementReasons WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetBoolean(1));
    }

    private async Task<long> HistoryCount(Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM HistoryEntries WHERE EntityType = @type AND EntityId = @id";
        command.Parameters.AddWithValue("@type", MovementReasonType);
        command.Parameters.AddWithValue("@id", id);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync(Url);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Read_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var reason = await CreateReason(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{reason.Id}");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.PostAsJsonAsync(Url, new { name = Unique($"Auth {caller}") });

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Rename_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var reason = await CreateReason(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await Rename(client, reason.Id, Unique("Neu"), reason.ETag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task SetActive_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var reason = await CreateReason(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await SetActive(client, reason.Id, false, reason.ETag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.NoContent)]
    public async Task Delete_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var reason = await CreateReason(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{reason.Id}", reason.ETag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task History_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var reason = await CreateReason(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{reason.Id}/history");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task List_ReturnsTheFiveFixedReasonsWithTheirKinds()
    {
        var response = await Admin().GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fixedReasons = (await ReadJson(response)).EnumerateArray()
            .Where(e => e.GetProperty("fixedKind").ValueKind == JsonValueKind.String)
            .Select(e => (Id: e.GetProperty("id").GetGuid(), Name: e.GetProperty("name").GetString()!, Kind: e.GetProperty("fixedKind").GetString()!, IsActive: e.GetProperty("isActive").GetBoolean()))
            .ToDictionary(r => r.Id);
        Assert.Equal("Einkauf", fixedReasons[PurchaseId].Name);
        Assert.Equal("purchase", fixedReasons[PurchaseId].Kind);
        Assert.Equal("Verkauf", fixedReasons[SaleId].Name);
        Assert.Equal("sale", fixedReasons[SaleId].Kind);
        Assert.Equal("Umlagerung", fixedReasons[TransferId].Name);
        Assert.Equal("transfer", fixedReasons[TransferId].Kind);
        Assert.Equal("Storno", fixedReasons[ReversalId].Name);
        Assert.Equal("reversal", fixedReasons[ReversalId].Kind);
        Assert.Equal("Inventur", fixedReasons[InventoryId].Name);
        Assert.Equal("inventory", fixedReasons[InventoryId].Kind);
        Assert.All(fixedReasons.Values, reason => Assert.True(reason.IsActive));
    }

    [Fact]
    public async Task List_ShowsAdminCreatedReasonWithNullFixedKind()
    {
        var reason = await CreateReason(Admin());

        var list = await ReadJson(await Admin().GetAsync(Url));

        var item = list.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == reason.Id);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("fixedKind").ValueKind);
    }

    [Fact]
    public async Task Create_TrimsName_ReturnsActiveReasonWithETagAndLocationHeader()
    {
        using var client = Admin();
        var name = Unique("Bruch");

        var response = await client.PostAsJsonAsync(Url, new { name = $"  {name}  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("fixedKind").ValueKind);
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal($"{Url}/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal(1, await HistoryCount(id));
    }

    [Theory]
    [InlineData("{}", "required")]
    [InlineData("{\"name\":\"  \"}", "required")]
    [InlineData("{\"name\":\"a\\tb\"}", "invalidCharacters")]
    public async Task Create_RefusesInvalidName_SavesNothing(string body, string code)
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_NameOfAFixedReasonInAnotherCapitalisation_IsDuplicate()
    {
        using var client = Admin();

        var response = await client.PostAsJsonAsync(Url, new { name = "einkauf" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_DuplicateOfAnAdminReason_IsDuplicateAndWritesNothing()
    {
        using var client = Admin();
        var reason = await CreateReason(client);

        var response = await client.PostAsJsonAsync(Url, new { name = reason.Name.ToUpperInvariant() });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        Assert.Equal(1, await HistoryCount(reason.Id));
    }

    [Fact]
    public async Task Rename_WithCurrentETag_SavesNewNameAndChangedEntry()
    {
        using var client = Admin();
        var reason = await CreateReason(client);
        var newName = Unique("Bruch neu");

        var response = await Rename(client, reason.Id, newName, reason.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((newName, true), await Row(reason.Id));
        var history = await ReadJson(await client.GetAsync($"{Url}/{reason.Id}/history"));
        Assert.Equal("Changed", history.EnumerateArray().First().GetProperty("event").GetString());
    }

    [Fact]
    public async Task Create_WithoutCorrectionDirection_DefaultsToBoth()
    {
        using var client = Admin();

        var response = await client.PostAsJsonAsync(Url, new { name = Unique("Default") });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("both", (await ReadJson(response)).GetProperty("correctionDirection").GetString());
    }

    [Theory]
    [InlineData("increase")]
    [InlineData("decrease")]
    public async Task Create_WithCorrectionDirection_StoresItAndListsIt(string direction)
    {
        using var client = Admin();
        var name = Unique("Richtung");

        var response = await client.PostAsJsonAsync(Url, new { name, correctionDirection = direction });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadJson(response);
        Assert.Equal(direction, created.GetProperty("correctionDirection").GetString());
        var list = await ReadJson(await client.GetAsync(Url));
        Assert.Equal(direction, list.EnumerateArray().Single(r => r.GetProperty("name").GetString() == name).GetProperty("correctionDirection").GetString());
    }

    [Fact]
    public async Task Create_WithUnknownCorrectionDirection_Returns400()
    {
        using var client = Admin();

        var response = await client.PostAsJsonAsync(Url, new { name = Unique("Falsch"), correctionDirection = "sideways" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalid"], Errors(await ReadJson(response), "correctionDirection"));
    }

    [Fact]
    public async Task Update_ChangesCorrectionDirection_AndRecordsItInTheHistory()
    {
        using var client = Admin();
        var reason = await CreateReason(client);

        var response = await Send(client, HttpMethod.Put, $"{Url}/{reason.Id}", reason.ETag,
            Json(JsonSerializer.Serialize(new { name = reason.Name, correctionDirection = "decrease" })));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("decrease", (await ReadJson(response)).GetProperty("correctionDirection").GetString());
        var history = await ReadJson(await client.GetAsync($"{Url}/{reason.Id}/history"));
        var changes = history.EnumerateArray().First().GetProperty("changes").EnumerateArray().ToArray();
        var change = Assert.Single(changes);
        Assert.Equal("correctionDirection", change.GetProperty("field").GetString());
        Assert.Equal("both", change.GetProperty("old").GetString());
        Assert.Equal("decrease", change.GetProperty("new").GetString());
    }

    [Fact]
    public async Task Update_WithoutCorrectionDirection_KeepsIt()
    {
        using var client = Admin();
        var post = await client.PostAsJsonAsync(Url, new { name = Unique("Behalten"), correctionDirection = "increase" });
        var etag = post.Headers.ETag!.Tag;
        var id = (await ReadJson(post)).GetProperty("id").GetGuid();

        var response = await Rename(client, id, Unique("Behalten neu"), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("increase", (await ReadJson(response)).GetProperty("correctionDirection").GetString());
    }

    [Fact]
    public async Task FixedReasons_AreListedWithDirectionBoth_AndRefuseChangingIt()
    {
        using var client = Admin();
        var list = await ReadJson(await client.GetAsync(Url));
        Assert.All(list.EnumerateArray().Where(r => r.GetProperty("fixedKind").ValueKind != JsonValueKind.Null),
            r => Assert.Equal("both", r.GetProperty("correctionDirection").GetString()));
        var before = await HistoryCount(PurchaseId);

        var response = await Send(client, HttpMethod.Put, $"{Url}/{PurchaseId}", null,
            Json("{\"name\":\"Einkauf\",\"correctionDirection\":\"decrease\"}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("fixedReason", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(before, await HistoryCount(PurchaseId));
    }

    [Fact]
    public async Task Rename_WithStaleETag_Returns412()
    {
        using var client = Admin();
        var reason = await CreateReason(client);
        Assert.Equal(HttpStatusCode.OK, (await Rename(client, reason.Id, Unique("Erst"), reason.ETag)).StatusCode);

        var response = await Rename(client, reason.Id, Unique("Zweit"), reason.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    [Fact]
    public async Task Rename_WithoutIfMatch_Returns428()
    {
        using var client = Admin();
        var reason = await CreateReason(client);

        var response = await Rename(client, reason.Id, Unique("Ohne"), null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Theory]
    [InlineData("Einkauf", "00000000-0000-7000-8000-000000000001")]
    [InlineData("Verkauf", "00000000-0000-7000-8000-000000000002")]
    [InlineData("Umlagerung", "00000000-0000-7000-8000-000000000003")]
    [InlineData("Storno", "00000000-0000-7000-8000-000000000004")]
    [InlineData("Inventur", "00000000-0000-7000-8000-000000000005")]
    public async Task FixedReason_CannotBeRenamed_DeactivatedOrDeleted_AndNothingChanges(string name, string id)
    {
        using var client = Admin();
        var fixedId = Guid.Parse(id);
        var etag = (await ReadJson(await client.GetAsync($"{Url}/{fixedId}"))).GetProperty("etag").GetString()!;
        var historyBefore = await HistoryCount(fixedId);

        var renamed = await Rename(client, fixedId, Unique("Anders"), etag);
        var deactivated = await SetActive(client, fixedId, false, etag);
        var deleted = await Send(client, HttpMethod.Delete, $"{Url}/{fixedId}", etag);

        foreach (var response in new[] { renamed, deactivated, deleted })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var problem = await ReadJson(response);
            Assert.Equal("fixedReason", problem.GetProperty("code").GetString());
        }

        Assert.Equal((name, true), await Row(fixedId));
        Assert.Equal(historyBefore, await HistoryCount(fixedId));
    }

    [Fact]
    public async Task FixedReason_RefusedAsAdminBeforeAnyOtherCheck_EvenWithAStaleETag()
    {
        using var client = Admin();

        var response = await Rename(client, PurchaseId, Unique("Anders"), "\"0000000000000001\"");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("fixedReason", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_UnusedAdminReason_Returns204()
    {
        using var client = Admin();
        var reason = await CreateReason(client);

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{reason.Id}", reason.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{reason.Id}")).StatusCode);
    }

    [Fact]
    public async Task Deactivate_ThenReactivate_AdminReason()
    {
        using var client = Admin();
        var reason = await CreateReason(client);

        var deactivated = await SetActive(client, reason.Id, false, reason.ETag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var reactivated = await SetActive(client, reason.Id, true, deactivated.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        var history = await ReadJson(await client.GetAsync($"{Url}/{reason.Id}/history"));
        Assert.Equal(["Reactivated", "Deactivated", "Created"], history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray());
    }
}
