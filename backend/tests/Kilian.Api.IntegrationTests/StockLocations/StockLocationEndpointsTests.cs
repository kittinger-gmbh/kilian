using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.StockLocations;

/// <summary>
/// <c>/api/stock-locations</c> (US1; FR-002–FR-006; data-model.md "StockLocation", "History"; research R4, R5, R7).
/// Reference rules (stock at a location, movements referring to it) are in <see cref="StockLocationReferenceTests"/>.
/// </summary>
public sealed class StockLocationEndpointsTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/stock-locations";
    private const byte StockLocationType = 5; // HistoryEntityType.StockLocation

    private readonly KilianFactory _factory;

    public StockLocationEndpointsTests(KilianFactory factory) => _factory = factory;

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

    private async Task<Created> CreateLocation(HttpClient client, string? name = null)
    {
        name ??= Unique("Lager");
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
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, IsActive FROM StockLocations WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetBoolean(1));
    }

    private async Task<long> HistoryCount(Guid id)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM HistoryEntries WHERE EntityType = @type AND EntityId = @id";
        command.Parameters.AddWithValue("@type", StockLocationType);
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
        var location = await CreateLocation(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{location.Id}");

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
        var location = await CreateLocation(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await Rename(client, location.Id, Unique("Neu"), location.ETag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task SetActive_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var location = await CreateLocation(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await SetActive(client, location.Id, false, location.ETag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.NoContent)]
    public async Task Delete_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var location = await CreateLocation(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{location.Id}", location.ETag);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task History_ByCaller(Caller caller, HttpStatusCode expected)
    {
        var location = await CreateLocation(Admin());
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{location.Id}/history");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Create_TrimsName_ReturnsActiveLocationWithETagAndLocationHeader()
    {
        using var client = Admin();
        var name = Unique("Laden");

        var response = await client.PostAsJsonAsync(Url, new { name = $"  {name}  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal($"{Url}/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal(json.GetProperty("etag").GetString(), response.Headers.ETag!.Tag);
        Assert.Equal((name, true), await Row(id));
        Assert.Equal(1, await HistoryCount(id));
    }

    [Theory]
    [InlineData("{}", "required")]
    [InlineData("{\"name\":\"\"}", "required")]
    [InlineData("{\"name\":\"   \"}", "required")]
    [InlineData("{\"name\":\"a\\nb\"}", "invalidCharacters")]
    [InlineData("{\"name\":\"a\\u007Fb\"}", "invalidCharacters")]
    public async Task Create_RefusesInvalidName_SavesNothing(string body, string code)
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_AcceptsOneAndHundredCharacters_RefusesHundredAndOne()
    {
        using var client = Admin();
        var one = new string('x', 1);
        var hundred = new string('y', 100);
        var tooLong = new string('z', 101);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Url, new { name = one })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Url, new { name = hundred })).StatusCode);

        var response = await client.PostAsJsonAsync(Url, new { name = tooLong });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_RefusesNameThatDiffersOnlyInCapitalisationOrSpaces_WithDuplicate()
    {
        using var client = Admin();
        var name = Unique("Keller");
        await CreateLocation(client, name);

        var response = await client.PostAsJsonAsync(Url, new { name = $"{name.ToUpperInvariant()}  " });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_DuplicateOfADeactivatedLocation_IsRefused()
    {
        using var client = Admin();
        var location = await CreateLocation(client);
        var deactivated = await SetActive(client, location.Id, false, location.ETag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var response = await client.PostAsJsonAsync(Url, new { name = location.Name.ToLowerInvariant() });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task List_ReturnsActiveAndDeactivatedLocationsSortedByName()
    {
        using var client = Admin();
        var prefix = Unique("Sort");
        var b = await CreateLocation(client, $"{prefix} b");
        var a = await CreateLocation(client, $"{prefix} A");
        await SetActive(client, b.Id, false, b.ETag);

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ReadJson(response)).EnumerateArray()
            .Where(e => e.GetProperty("name").GetString()!.StartsWith(prefix, StringComparison.Ordinal))
            .Select(e => (Name: e.GetProperty("name").GetString()!, IsActive: e.GetProperty("isActive").GetBoolean()))
            .ToArray();
        Assert.Equal([($"{prefix} A", true), ($"{prefix} b", false)], items);
    }

    [Fact]
    public async Task Details_ShowStampsWithActorForAdmins_AndWithoutActorForUsers()
    {
        var location = await CreateLocation(Admin());

        var asAdmin = await ReadJson(await Admin().GetAsync($"{Url}/{location.Id}"));
        using var user = _factory.CreateClientAs(Caller.User);
        var asUser = await ReadJson(await user.GetAsync($"{Url}/{location.Id}"));

        Assert.Equal(location.Name, asAdmin.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.String, asAdmin.GetProperty("created").GetProperty("by").ValueKind);
        // The actor is left out of the stamp (not null) for callers without the manage permission.
        Assert.False(asUser.GetProperty("created").TryGetProperty("by", out _));
        Assert.False(asUser.GetProperty("lastChanged").TryGetProperty("by", out _));
    }

    [Fact]
    public async Task Rename_WithCurrentETag_SavesTrimmedNameNewETagAndChangedEntry()
    {
        using var client = Admin();
        var location = await CreateLocation(client);
        var newName = Unique("Lager Keller");

        var response = await Rename(client, location.Id, $"  {newName}  ", location.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(location.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(newName, (await ReadJson(response)).GetProperty("name").GetString());
        Assert.Equal((newName, true), await Row(location.Id));

        var history = await ReadJson(await client.GetAsync($"{Url}/{location.Id}/history"));
        var entry = history.EnumerateArray().First();
        Assert.Equal("Changed", entry.GetProperty("event").GetString());
        var change = entry.GetProperty("changes").EnumerateArray().Single();
        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal(location.Name, change.GetProperty("old").GetString());
        Assert.Equal(newName, change.GetProperty("new").GetString());
    }

    [Fact]
    public async Task Rename_WithStaleETag_Returns412AndSavesNothing()
    {
        using var client = Admin();
        var location = await CreateLocation(client);
        Assert.Equal(HttpStatusCode.OK, (await Rename(client, location.Id, Unique("Erst"), location.ETag)).StatusCode);

        var response = await Rename(client, location.Id, Unique("Zweit"), location.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(2, await HistoryCount(location.Id));
    }

    [Fact]
    public async Task Rename_WithoutIfMatch_Returns428()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var response = await Rename(client, location.Id, Unique("Ohne"), null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Rename_UnknownId_Returns404()
    {
        var response = await Rename(Admin(), Guid.NewGuid(), Unique("Nichts"), "\"0000000000000001\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Rename_ToAnotherLocationsName_Returns409DuplicateAndSavesNothing()
    {
        using var client = Admin();
        var existing = await CreateLocation(client);
        var location = await CreateLocation(client);

        var response = await Rename(client, location.Id, existing.Name.ToUpperInvariant(), location.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        Assert.Equal((location.Name, true), await Row(location.Id));
        Assert.Equal(1, await HistoryCount(location.Id));
    }

    [Fact]
    public async Task Rename_WithUnchangedName_IsNoOpWithoutHistoryEntry()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var response = await Rename(client, location.Id, location.Name, location.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(location.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(1, await HistoryCount(location.Id));
    }

    [Fact]
    public async Task Deactivate_ThenReactivate_ChangeFlagWithOneEntryEach()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var deactivated = await SetActive(client, location.Id, false, location.ETag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.False((await ReadJson(deactivated)).GetProperty("isActive").GetBoolean());
        var reactivated = await SetActive(client, location.Id, true, deactivated.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        Assert.True((await ReadJson(reactivated)).GetProperty("isActive").GetBoolean());

        Assert.Equal((location.Name, true), await Row(location.Id));
        var history = await ReadJson(await client.GetAsync($"{Url}/{location.Id}/history"));
        Assert.Equal(["Reactivated", "Deactivated", "Created"], history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray());
    }

    [Fact]
    public async Task SetActive_ToTheCurrentState_IsNoOpWithoutHistoryEntry()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var response = await SetActive(client, location.Id, true, location.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await HistoryCount(location.Id));
    }

    [Fact]
    public async Task SetActive_WithStaleETag_Returns412AndKeepsState()
    {
        using var client = Admin();
        var location = await CreateLocation(client);
        Assert.Equal(HttpStatusCode.OK, (await Rename(client, location.Id, Unique("Neu"), location.ETag)).StatusCode);

        var response = await SetActive(client, location.Id, false, location.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.True((await Row(location.Id)).IsActive);
    }

    [Fact]
    public async Task SetActive_WithoutBooleanBody_Returns400()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var response = await Send(client, HttpMethod.Put, $"{Url}/{location.Id}/active", location.ETag, Json("{}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "isActive"));
    }

    [Fact]
    public async Task Delete_UnusedLocation_Returns204_AndKeepsItsHistory()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{location.Id}", location.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{location.Id}")).StatusCode);
        var history = await ReadJson(await client.GetAsync($"{Url}/{location.Id}/history"));
        Assert.Equal(["Deleted", "Created"], history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray());
    }

    [Fact]
    public async Task Delete_WithStaleETag_Returns412AndKeepsLocation()
    {
        using var client = Admin();
        var location = await CreateLocation(client);
        Assert.Equal(HttpStatusCode.OK, (await Rename(client, location.Id, Unique("Neu"), location.ETag)).StatusCode);

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{location.Id}", location.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{Url}/{location.Id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_WithoutIfMatch_Returns428()
    {
        using var client = Admin();
        var location = await CreateLocation(client);

        var response = await Send(client, HttpMethod.Delete, $"{Url}/{location.Id}", null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Refused_Create_WritesNoHistory()
    {
        using var client = Admin();
        var name = Unique("Doppelt");
        await CreateLocation(client, name);

        var response = await client.PostAsJsonAsync(Url, new { name });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var list = await ReadJson(await client.GetAsync(Url));
        Assert.Single(list.EnumerateArray(), e => e.GetProperty("name").GetString() == name);
    }
}
