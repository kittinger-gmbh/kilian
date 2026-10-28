using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>PUT /api/vendors/{id} (US2; data-model.md, research R4, R5, R7, R9).</summary>
public sealed class UpdateVendorTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";
    private const byte ChangedEvent = 1; // VendorEvent.Changed

    private readonly KilianFactory _factory;

    public UpdateVendorTests(KilianFactory factory) => _factory = factory;

    private sealed record Created(Guid Id, string Name, string ETag);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static StringContent Json(string json, string mediaType = "application/json") =>
        new(json, Encoding.UTF8, mediaType);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private async Task<Created> CreateVendor(HttpClient client, string? name = null, double factor = 2.5)
    {
        name ??= Unique("Update");
        var response = await client.PostAsJsonAsync(Url, new { name, calculationFactor = factor });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Created(json.GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, object body, string? ifMatch) =>
        Put(client, id, Json(JsonSerializer.Serialize(body)), ifMatch);

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, HttpContent content, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}") { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private async Task<(string Name, decimal Factor, bool IsActive)> Row(Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, CalculationFactor, IsActive FROM Vendors WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetDecimal(1), reader.GetBoolean(2));
    }

    private async Task<long> HistoryCount(Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM HistoryEntries WHERE EntityType = 0 AND EntityId = @id";
        command.Parameters.AddWithValue("@id", id);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task Execute(string sql, Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Update_Returns200WithNewETag_AndSavesTrimmedValues()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var newName = Unique("Renamed");

        var response = await Put(client, vendor.Id, new { name = $"  {newName}  ", calculationFactor = 3.25 }, vendor.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(vendor.Id, json.GetProperty("id").GetGuid());
        Assert.Equal(newName, json.GetProperty("name").GetString());
        Assert.Equal(3.25m, json.GetProperty("calculationFactor").GetDecimal());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        var etag = response.Headers.ETag;
        Assert.NotNull(etag);
        Assert.False(etag.IsWeak);
        Assert.Matches("^\"[0-9A-F]{16}\"$", etag.Tag);
        Assert.NotEqual(vendor.ETag, etag.Tag);
        Assert.Equal(etag.Tag, json.GetProperty("etag").GetString());
        Assert.Equal((newName, 3.25m, true), await Row(vendor.Id));
    }

    [Theory]
    [InlineData("{}", "required", "required")]
    [InlineData("{\"name\":\"   \",\"calculationFactor\":0.99}", "required", "outOfRange")]
    [InlineData("{\"name\":\"x\"}", null, "required")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":\"abc\"}", null, "required")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":10}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":2.555}", null, "tooManyDecimals")]
    [InlineData("{\"name\":\"a\\nb\",\"calculationFactor\":2}", "invalidCharacters", null)]
    [InlineData("{\"name\":\"a\\u007Fb\",\"calculationFactor\":2}", "invalidCharacters", null)]
    public async Task Update_ReportsErrorCodePerField_AndSavesNothing(string body, string? nameCode, string? factorCode)
    {
        using var client = Admin();
        var vendor = await CreateVendor(client, factor: 2.5);

        var response = await Put(client, vendor.Id, Json(body), vendor.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        var errors = problem.GetProperty("errors");
        if (nameCode is null)
        {
            Assert.False(errors.TryGetProperty("name", out _));
        }
        else
        {
            Assert.Equal([nameCode], Errors(problem, "name"));
        }

        if (factorCode is null)
        {
            Assert.False(errors.TryGetProperty("calculationFactor", out _));
        }
        else
        {
            Assert.Equal([factorCode], Errors(problem, "calculationFactor"));
        }

        Assert.Equal((vendor.Name, 2.5m, true), await Row(vendor.Id));
        Assert.Equal(1, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task Update_NameOf100Characters_IsAccepted_101IsTooLong()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var ok = Guid.NewGuid().ToString("N") + new string('a', 68);

        var tooLong = await Put(client, vendor.Id, new { name = ok + "a", calculationFactor = 2 }, vendor.ETag);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(tooLong), "name"));

        var accepted = await Put(client, vendor.Id, new { name = ok, calculationFactor = 2 }, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_DuplicateOfAnotherVendor_Returns409_AndSavesNothing(bool deactivatedOther)
    {
        using var client = Admin();
        var other = await CreateVendor(client, Unique("Other"));
        if (deactivatedOther)
        {
            await Execute("UPDATE Vendors SET IsActive = 0 WHERE Id = @id", other.Id);
        }

        var vendor = await CreateVendor(client);

        var response = await Put(client, vendor.Id, new { name = other.Name.ToUpperInvariant(), calculationFactor = 4 }, vendor.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        Assert.Equal((vendor.Name, 2.5m, true), await Row(vendor.Id));
        Assert.Equal(1, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task Update_RenamingToDifferentCapitalisationOfOwnName_Succeeds()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client, Unique("Capital Case"));
        var recased = vendor.Name.ToUpperInvariant();

        var response = await Put(client, vendor.Id, new { name = recased, calculationFactor = 2.5 }, vendor.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(recased, (await Row(vendor.Id)).Name);
        Assert.Equal(2, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task Update_DeactivatedVendor_CanBeEdited_AndStaysDeactivated()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        await Execute("UPDATE Vendors SET IsActive = 0 WHERE Id = @id", vendor.Id);
        var current = await client.GetAsync($"{Url}/{vendor.Id}");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var etag = current.Headers.ETag!.Tag;
        var newName = Unique("Still off");

        var response = await Put(client, vendor.Id, new { name = newName, calculationFactor = 5 }, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadJson(response)).GetProperty("isActive").GetBoolean());
        Assert.Equal((newName, 5m, false), await Row(vendor.Id));
    }

    [Fact]
    public async Task Update_IgnoresIsActiveInBody()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var response = await Put(client, vendor.Id,
            Json($"{{\"name\":\"{Unique("Body")}\",\"calculationFactor\":2,\"isActive\":false}}"), vendor.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await Row(vendor.Id)).IsActive);
    }

    [Fact]
    public async Task Update_NoChange_Returns200WithUnchangedETag_AndNoHistoryEntry()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var response = await Put(client, vendor.Id, new { name = $"  {vendor.Name} ", calculationFactor = 2.50 }, vendor.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(vendor.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(vendor.ETag, (await ReadJson(response)).GetProperty("etag").GetString());
        Assert.Equal(1, await HistoryCount(vendor.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task Update_WithoutUsableIfMatch_Returns428_AndSavesNothing(string? ifMatch)
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var response = await Put(client, vendor.Id, new { name = Unique("No match"), calculationFactor = 3 }, ifMatch);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.Equal((vendor.Name, 2.5m, true), await Row(vendor.Id));
        Assert.Equal(1, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task Update_UnknownId_Returns404_BeforeTheETagIsChecked()
    {
        using var client = Admin();
        var body = new { name = Unique("Ghost"), calculationFactor = 3 };

        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, Guid.NewGuid(), body, "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, Guid.NewGuid(), body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, Guid.NewGuid(), body, "*")).StatusCode);
    }

    [Fact]
    public async Task Update_AfterVendorWasDeleted_Returns404()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        await Execute("DELETE FROM Vendors WHERE Id = @id", vendor.Id);

        var response = await Put(client, vendor.Id, new { name = Unique("Gone"), calculationFactor = 3 }, vendor.ETag);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_WithStaleETag_Returns412_AndNothingChanges()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var first = await Put(client, vendor.Id, new { name = vendor.Name, calculationFactor = 3 }, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var historyAfterFirst = await HistoryCount(vendor.Id);

        var stale = await Put(client, vendor.Id, new { name = Unique("Stale"), calculationFactor = 9 }, vendor.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal((vendor.Name, 3m, true), await Row(vendor.Id));
        Assert.Equal(historyAfterFirst, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task Update_WithStaleETagAndInvalidBody_Returns412OrValidationButSavesNothing()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        Assert.Equal(HttpStatusCode.OK,
            (await Put(client, vendor.Id, new { name = vendor.Name, calculationFactor = 3 }, vendor.ETag)).StatusCode);

        var response = await Put(client, vendor.Id, new { name = "", calculationFactor = 3 }, vendor.ETag);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.PreconditionFailed, HttpStatusCode.BadRequest });
        Assert.Equal((vendor.Name, 3m, true), await Row(vendor.Id));
    }

    [Fact]
    public async Task Update_TwoSimultaneousSavesWithSameETag_OneOkOnePreconditionFailed()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        using var a = Admin();
        using var b = Admin();
        using var gate = new ManualResetEventSlim(false);
        var nameA = Unique("Race A");
        var nameB = Unique("Race B");

        Task<HttpResponseMessage> Send(HttpClient c, string name, double factor) => Task.Run(() =>
        {
            gate.Wait();
            return Put(c, vendor.Id, new { name, calculationFactor = factor }, vendor.ETag);
        });

        var first = Send(a, nameA, 3);
        var second = Send(b, nameB, 4);
        gate.Set();
        var responses = await Task.WhenAll(first, second);

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.PreconditionFailed],
            responses.Select(r => r.StatusCode).Order().ToArray());
        var row = await Row(vendor.Id);
        var winner = responses[0].StatusCode == HttpStatusCode.OK ? (nameA, 3m) : (nameB, 4m);
        Assert.Equal(winner, (row.Name, row.Factor));
        Assert.Equal(2, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task Update_WritesOneChangedEntryWithOnlyChangedFields_AndNoneForRefusedRequests()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client, factor: 2.5);
        var newName = Unique("History");

        var both = await Put(client, vendor.Id, new { name = newName, calculationFactor = 2.8 }, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, both.StatusCode);
        var etag = both.Headers.ETag!.Tag;
        var factorOnly = await Put(client, vendor.Id, new { name = newName, calculationFactor = 3 }, etag);
        Assert.Equal(HttpStatusCode.OK, factorOnly.StatusCode);

        var countBefore = await HistoryCount(vendor.Id);
        Assert.Equal(3, countBefore);
        Assert.Equal(HttpStatusCode.PreconditionFailed,
            (await Put(client, vendor.Id, new { name = Unique("Refused"), calculationFactor = 5 }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Put(client, vendor.Id, new { name = "", calculationFactor = 5 }, factorOnly.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Put(client, vendor.Id, new { name = newName, calculationFactor = 3 }, factorOnly.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(countBefore, await HistoryCount(vendor.Id));

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT [Event], ActorId, ActorName, OccurredAt, Changes FROM HistoryEntries WHERE EntityType = 0 AND EntityId = @id AND [Event] = @event ORDER BY Id";
        command.Parameters.AddWithValue("@id", vendor.Id);
        command.Parameters.AddWithValue("@event", ChangedEvent);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal("11111111-1111-1111-1111-111111111111", reader.GetString(1));
        Assert.Equal("Test Person", reader.GetString(2));
        Assert.Equal(KilianFactory.FixedNow, reader.GetDateTimeOffset(3));
        using (var changes = JsonDocument.Parse(reader.GetString(4)))
        {
            Assert.Equal(2, changes.RootElement.GetArrayLength());
            var byField = changes.RootElement.EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
            Assert.Equal(vendor.Name, byField["name"].GetProperty("old").GetString());
            Assert.Equal(newName, byField["name"].GetProperty("new").GetString());
            Assert.Equal(2.5m, byField["calculationFactor"].GetProperty("old").GetDecimal());
            Assert.Equal(2.8m, byField["calculationFactor"].GetProperty("new").GetDecimal());
        }

        Assert.True(await reader.ReadAsync());
        using (var changes = JsonDocument.Parse(reader.GetString(4)))
        {
            var only = Assert.Single(changes.RootElement.EnumerateArray());
            Assert.Equal("calculationFactor", only.GetProperty("field").GetString());
            Assert.Equal(2.8m, only.GetProperty("old").GetDecimal());
            Assert.Equal(3m, only.GetProperty("new").GetDecimal());
        }

        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task Update_BodyOver16KB_IsRefused_AndWrongContentTypeIs415()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var big = JsonSerializer.Serialize(new { name = Unique("Huge"), calculationFactor = 2, notes = new string('x', 17 * 1024) });

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put(client, vendor.Id, Json(big), vendor.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,
            (await Put(client, vendor.Id, Json("{\"name\":\"x\",\"calculationFactor\":2}", "text/plain"), vendor.ETag)).StatusCode);
        Assert.Equal((vendor.Name, 2.5m, true), await Row(vendor.Id));
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Update_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = Admin();
        var vendor = await CreateVendor(admin);
        using var client = _factory.CreateClientAs(caller);
        var newName = Unique($"Auth {caller}");

        var response = await Put(client, vendor.Id, new { name = newName, calculationFactor = 3 }, vendor.ETag);

        Assert.Equal(expected, response.StatusCode);
        var saved = await Row(vendor.Id);
        Assert.Equal(expected == HttpStatusCode.OK ? newName : vendor.Name, saved.Name);
    }
}
