using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>GET /api/vendors/{id} and GET /api/vendors/{id}/history (US2; data-model.md, research R7, FR-012d to FR-012g).</summary>
public sealed class VendorDetailsAndHistoryTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";
    private const string AdminName = "Test Person";
    private const string ActorOid = "11111111-1111-1111-1111-111111111111";

    private readonly KilianFactory _factory;

    public VendorDetailsAndHistoryTests(KilianFactory factory) => _factory = factory;

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private async Task<(Guid Id, string ETag)> CreateVendor(HttpClient client, string? name = null)
    {
        var response = await client.PostAsJsonAsync(Url, new { name = name ?? Unique("Details"), calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, object body, string etag)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}") { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return client.SendAsync(request);
    }

    private async Task Execute(string sql, Action<SqlParameterCollection> parameters)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        parameters(command.Parameters);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Inserts a history entry directly, with a distinctive actor id that must never leave the server.</summary>
    private Task SeedEntry(Guid vendorId, byte @event, DateTimeOffset at, string actorName, string changes, string actorId = "seed-actor-oid") =>
        Execute(
            "INSERT INTO HistoryEntries (EntityType, EntityId, [Event], OccurredAt, ActorId, ActorName, Changes) VALUES (0, @v, @e, @at, @aid, @an, @c)",
            p =>
            {
                p.AddWithValue("@v", vendorId);
                p.AddWithValue("@e", @event);
                p.AddWithValue("@at", at);
                p.AddWithValue("@aid", actorId);
                p.AddWithValue("@an", actorName);
                p.AddWithValue("@c", changes);
            });

    // ---- GET /api/vendors/{id} ----

    [Fact]
    public async Task Get_ReturnsVendorWithETagAndStamps_ForAdminIncludingBy()
    {
        using var admin = Admin();
        var name = Unique("Detail Admin");
        var createdAt = _factory.Time.GetUtcNow();
        var (id, etag) = await CreateVendor(admin, name);

        var response = await admin.GetAsync($"{Url}/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        Assert.False(response.Headers.ETag.IsWeak);
        var vendor = await ReadJson(response);
        Assert.Equal(id, vendor.GetProperty("id").GetGuid());
        Assert.Equal(name, vendor.GetProperty("name").GetString());
        Assert.Equal(2.5m, vendor.GetProperty("calculationFactor").GetDecimal());
        Assert.True(vendor.GetProperty("isActive").GetBoolean());
        Assert.Equal(etag, vendor.GetProperty("etag").GetString());
        foreach (var stamp in new[] { "created", "lastChanged" })
        {
            Assert.Equal(createdAt, vendor.GetProperty(stamp).GetProperty("at").GetDateTimeOffset());
            Assert.Equal(AdminName, vendor.GetProperty(stamp).GetProperty("by").GetString());
        }
    }

    [Fact]
    public async Task Get_ForUser_Returns200WithoutBy()
    {
        using var admin = Admin();
        var createdAt = _factory.Time.GetUtcNow();
        var (id, _) = await CreateVendor(admin);
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.GetAsync($"{Url}/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        var vendor = await ReadJson(response);
        foreach (var stamp in new[] { "created", "lastChanged" })
        {
            Assert.Equal(createdAt, vendor.GetProperty(stamp).GetProperty("at").GetDateTimeOffset());
            Assert.False(vendor.GetProperty(stamp).TryGetProperty("by", out _));
        }

        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(AdminName, raw);
        Assert.DoesNotContain(ActorOid, raw);
    }

    [Fact]
    public async Task Get_CreatedIsOldestAndLastChangedIsNewestEntry()
    {
        using var admin = Admin();
        var created = _factory.Time.GetUtcNow();
        var (id, etag) = await CreateVendor(admin);
        var later = created.AddHours(5);
        await SeedEntry(id, 1, later, "Later Admin", "[{\"field\":\"calculationFactor\",\"old\":2.5,\"new\":3}]");
        await SeedEntry(id, 1, created.AddHours(2), "Middle Admin", "[{\"field\":\"calculationFactor\",\"old\":2.5,\"new\":3}]");

        var vendor = await ReadJson(await admin.GetAsync($"{Url}/{id}"));

        Assert.Equal(created, vendor.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(AdminName, vendor.GetProperty("created").GetProperty("by").GetString());
        Assert.Equal(later, vendor.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
        Assert.Equal("Later Admin", vendor.GetProperty("lastChanged").GetProperty("by").GetString());
        Assert.False(string.IsNullOrEmpty(etag));
    }

    [Fact]
    public async Task Get_AfterUpdate_LastChangedMovesAndCreatedStays()
    {
        using var admin = Admin();
        var (id, etag) = await CreateVendor(admin);
        _factory.Time.Advance(TimeSpan.FromMinutes(10));
        var expectedLater = _factory.Time.GetUtcNow();

        var put = await Put(admin, id, new { name = Unique("Moved"), calculationFactor = 4 }, etag);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var response = await admin.GetAsync($"{Url}/{id}");
        var vendor = await ReadJson(response);
        Assert.Equal(put.Headers.ETag!.Tag, response.Headers.ETag!.Tag);
        Assert.True(vendor.GetProperty("created").GetProperty("at").GetDateTimeOffset() < expectedLater);
        Assert.Equal(expectedLater, vendor.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public async Task Get_UnknownId_Returns404()
    {
        using var admin = Admin();
        using var user = _factory.CreateClientAs(Caller.User);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Get_AfterVendorWasDeleted_Returns404()
    {
        using var admin = Admin();
        var (id, _) = await CreateVendor(admin);
        await Execute("DELETE FROM Vendors WHERE Id = @id", p => p.AddWithValue("@id", id));

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{id}")).StatusCode);
    }

    // ---- GET /api/vendors/{id}/history ----

    [Fact]
    public async Task History_IsNewestFirst_WithTypedChanges_AndNeverExposesActorId()
    {
        using var admin = Admin();
        var name = Unique("History");
        var (id, etag) = await CreateVendor(admin, name);
        var renamed = Unique("History renamed");
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        var put = await Put(admin, id, new { name = renamed, calculationFactor = 2.8 }, etag);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        await SeedEntry(id, 2, KilianFactory.FixedNow.AddYears(1), "Seed Admin",
            "[{\"field\":\"isActive\",\"old\":true,\"new\":false}]");

        var response = await admin.GetAsync($"{Url}/{id}/history");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("seed-actor-oid", raw);
        Assert.DoesNotContain(ActorOid, raw);
        Assert.DoesNotContain("actorId", raw, StringComparison.OrdinalIgnoreCase);
        var entries = JsonDocument.Parse(raw).RootElement.EnumerateArray().ToList();
        Assert.Equal(["Deactivated", "Changed", "Created"], entries.Select(e => e.GetProperty("event").GetString()!).ToArray());
        Assert.Equal(["Seed Admin", AdminName, AdminName], entries.Select(e => e.GetProperty("by").GetString()!).ToArray());
        Assert.True(entries[0].GetProperty("occurredAt").GetDateTimeOffset() > entries[1].GetProperty("occurredAt").GetDateTimeOffset());
        Assert.True(entries[1].GetProperty("occurredAt").GetDateTimeOffset() > entries[2].GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(3, entries.Select(e => e.GetProperty("id").GetInt64()).Distinct().Count());
        Assert.All(entries, e => Assert.Equal(
            ["by", "changes", "event", "id", "occurredAt"],
            e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray()));

        var deactivated = entries[0].GetProperty("changes").EnumerateArray().Single();
        Assert.Equal("isActive", deactivated.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.True, deactivated.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, deactivated.GetProperty("new").ValueKind);

        var changed = entries[1].GetProperty("changes").EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal(2, changed.Count);
        Assert.Equal(JsonValueKind.String, changed["name"].GetProperty("old").ValueKind);
        Assert.Equal(name, changed["name"].GetProperty("old").GetString());
        Assert.Equal(renamed, changed["name"].GetProperty("new").GetString());
        Assert.Equal(JsonValueKind.Number, changed["calculationFactor"].GetProperty("old").ValueKind);
        Assert.Equal(2.5m, changed["calculationFactor"].GetProperty("old").GetDecimal());
        Assert.Equal(2.8m, changed["calculationFactor"].GetProperty("new").GetDecimal());

        var createdChanges = entries[2].GetProperty("changes").EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal(JsonValueKind.Null, createdChanges["name"].GetProperty("old").ValueKind);
        Assert.Equal(name, createdChanges["name"].GetProperty("new").GetString());
        Assert.Equal(JsonValueKind.True, createdChanges["isActive"].GetProperty("new").ValueKind);
    }

    [Fact]
    public async Task History_EntriesWithSameTime_AreOrderedNewestIdFirst()
    {
        using var admin = Admin();
        var (id, _) = await CreateVendor(admin);
        var at = KilianFactory.FixedNow.AddDays(1);
        await SeedEntry(id, 2, at, "First", "[]");
        await SeedEntry(id, 3, at, "Second", "[]");

        var entries = (await ReadJson(await admin.GetAsync($"{Url}/{id}/history"))).EnumerateArray().ToList();

        Assert.Equal(["Reactivated", "Deactivated", "Created"], entries.Select(e => e.GetProperty("event").GetString()!).ToArray());
    }

    [Fact]
    public async Task History_IsStillReturned_AfterVendorWasDeleted()
    {
        using var admin = Admin();
        var name = Unique("Deleted");
        var (id, _) = await CreateVendor(admin, name);
        await SeedEntry(id, 4, KilianFactory.FixedNow.AddHours(1), "Deleting Admin",
            $"[{{\"field\":\"name\",\"old\":\"{name}\",\"new\":null}}]");
        await Execute("DELETE FROM Vendors WHERE Id = @id", p => p.AddWithValue("@id", id));

        var response = await admin.GetAsync($"{Url}/{id}/history");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJson(response)).EnumerateArray().ToList();
        Assert.Equal(["Deleted", "Created"], entries.Select(e => e.GetProperty("event").GetString()!).ToArray());
        Assert.Equal("Deleting Admin", entries[0].GetProperty("by").GetString());
        var change = entries[0].GetProperty("changes").EnumerateArray().Single();
        Assert.Equal(name, change.GetProperty("old").GetString());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public async Task History_UnknownIdWithoutEntries_Returns404()
    {
        using var admin = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{Guid.NewGuid()}/history")).StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task History_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = Admin();
        var (id, _) = await CreateVendor(admin);
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{id}/history");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = Admin();
        var (id, _) = await CreateVendor(admin);
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync($"{Url}/{id}");

        Assert.Equal(expected, response.StatusCode);
    }
}
