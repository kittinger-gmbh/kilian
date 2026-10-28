using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>POST /api/vendors and the list (US1; data-model.md, research R4, R5, R7, R9).</summary>
public sealed class CreateVendorTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";
    private const byte CreatedEvent = 0; // VendorEvent.Created

    private readonly KilianFactory _factory;

    public CreateVendorTests(KilianFactory factory) => _factory = factory;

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

    private async Task<long> HistoryCount(string where, Action<SqlParameterCollection>? parameters = null)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT_BIG(*) FROM HistoryEntries WHERE EntityType = 0 AND {where}";
        parameters?.Invoke(command.Parameters);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> VendorCount(string name)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM Vendors WHERE Name = @name";
        command.Parameters.AddWithValue("@name", name);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Seeds a vendor directly in the database (for example a deactivated one).</summary>
    private async Task SeedVendor(string name, bool isActive)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Vendors (Id, Name, CalculationFactor, IsActive) VALUES (@id, @name, 2.00, @active)";
        command.Parameters.AddWithValue("@id", Guid.NewGuid());
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@active", isActive);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Create_Returns201WithLocationAndETag_AndVendorIsActive()
    {
        using var client = Admin();
        var name = Unique("Dekowelt GmbH");

        var response = await client.PostAsJsonAsync(Url, new { name, calculationFactor = 2.5 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var vendor = await ReadJson(response);
        var id = vendor.GetProperty("id").GetGuid();
        Assert.Equal(name, vendor.GetProperty("name").GetString());
        Assert.Equal(2.5m, vendor.GetProperty("calculationFactor").GetDecimal());
        Assert.True(vendor.GetProperty("isActive").GetBoolean());
        var etag = response.Headers.ETag;
        Assert.NotNull(etag);
        Assert.False(etag.IsWeak);
        Assert.Matches("^\"[0-9A-F]{16}\"$", etag.Tag);
        Assert.Equal(etag.Tag, vendor.GetProperty("etag").GetString());
        Assert.NotNull(response.Headers.Location);
        Assert.EndsWith($"/api/vendors/{id}", response.Headers.Location.ToString());
    }

    [Fact]
    public async Task Create_TrimsName()
    {
        using var client = Admin();
        var name = Unique("Trimmed");

        var response = await client.PostAsJsonAsync(Url, new { name = $"  {name}  ", calculationFactor = 1 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(name, (await ReadJson(response)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task List_IsSortedByNameIgnoringCapitalisation_AndItemsCarryETag()
    {
        using var client = Admin();
        var tag = Guid.NewGuid().ToString("N");
        foreach (var name in new[] { $"{tag} zeta", $"{tag} Alpha", $"{tag} beta", $"{tag} Gamma" })
        {
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Url, new { name, calculationFactor = 1.5 })).StatusCode);
        }

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ReadJson(response)).EnumerateArray().ToList();
        var ours = items.Where(i => i.GetProperty("name").GetString()!.StartsWith(tag)).ToList();
        Assert.Equal(
            [$"{tag} Alpha", $"{tag} beta", $"{tag} Gamma", $"{tag} zeta"],
            ours.Select(i => i.GetProperty("name").GetString()!).ToArray());
        Assert.All(ours, i => Assert.Matches("^\"[0-9A-F]{16}\"$", i.GetProperty("etag").GetString()!));
        var all = items.Select(i => i.GetProperty("name").GetString()!).ToList();
        Assert.Equal(all.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList(), all);
    }

    [Fact]
    public async Task Create_WithInvalidInput_Returns400WithAllCodes_AndSavesNothing()
    {
        using var client = Admin();
        var before = await ReadJson(await client.GetAsync(Url));
        var count = await HistoryCount("1 = 1");

        var response = await client.PostAsJsonAsync(Url, new { name = "   ", calculationFactor = 0.99 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["required"], Errors(problem, "name"));
        Assert.Equal(["outOfRange"], Errors(problem, "calculationFactor"));
        Assert.Equal(before.GetArrayLength(), (await ReadJson(await client.GetAsync(Url))).GetArrayLength());
        Assert.Equal(count, await HistoryCount("1 = 1"));
    }

    [Theory]
    [InlineData("{}", "required", "required")]
    [InlineData("{\"name\":\"x\"}", null, "required")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":\"abc\"}", null, "required")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":0.8}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":10}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":25}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":9.991}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"calculationFactor\":2.555}", null, "tooManyDecimals")]
    [InlineData("{\"name\":\"a\\nb\",\"calculationFactor\":2}", "invalidCharacters", null)]
    [InlineData("{\"name\":\"a\\u007Fb\",\"calculationFactor\":2}", "invalidCharacters", null)]
    public async Task Create_ReportsErrorCodePerField(string body, string? nameCode, string? factorCode)
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json(body));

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
    }

    [Fact]
    public async Task Create_NameOf100Characters_IsAccepted_101IsTooLong()
    {
        using var client = Admin();
        var ok = Guid.NewGuid().ToString("N") + new string('a', 68);
        Assert.Equal(100, ok.Length);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Url, new { name = ok, calculationFactor = 2 })).StatusCode);

        var tooLong = await client.PostAsJsonAsync(Url, new { name = ok + "a", calculationFactor = 2 });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(tooLong), "name"));
    }

    [Theory]
    [InlineData("1.0", 1.0)]
    [InlineData("1.00", 1.00)]
    [InlineData("2.5", 2.5)]
    [InlineData("9.99", 9.99)]
    public async Task Create_AcceptsFactorsWithinRange(string factor, double expected)
    {
        using var client = Admin();
        var json = $"{{\"name\":\"{Unique("Factor")}\",\"calculationFactor\":{factor}}}";

        var response = await client.PostAsync(Url, Json(json));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((decimal)expected, (await ReadJson(response)).GetProperty("calculationFactor").GetDecimal());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_DuplicateName_Returns409(bool padded)
    {
        using var client = Admin();
        var suffix = Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync(Url, new { name = $"Dekowelt GmbH {suffix}", calculationFactor = 2 })).StatusCode);
        var duplicate = padded ? $" Dekowelt GmbH {suffix} " : $"dekowelt gmbh {suffix}";

        var response = await client.PostAsJsonAsync(Url, new { name = duplicate, calculationFactor = 3 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_DuplicateOfDeactivatedVendor_Returns409()
    {
        using var client = Admin();
        var name = Unique("Deaktiviert GmbH");
        await SeedVendor(name, isActive: false);

        var response = await client.PostAsJsonAsync(Url, new { name = name.ToUpperInvariant(), calculationFactor = 2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_IsAccentSensitive()
    {
        using var client = Admin();
        var suffix = Guid.NewGuid().ToString("N");

        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync(Url, new { name = $"Müller {suffix}", calculationFactor = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsJsonAsync(Url, new { name = $"Muller {suffix}", calculationFactor = 2 })).StatusCode);
    }

    [Fact]
    public async Task Create_TwoSimultaneousRequestsWithSameName_OneCreatedOneConflict()
    {
        var name = Unique("Race");
        using var a = Admin();
        using var b = Admin();
        using var gate = new ManualResetEventSlim(false);

        Task<HttpResponseMessage> Send(HttpClient c) => Task.Run(() =>
        {
            gate.Wait();
            return c.PostAsJsonAsync(Url, new { name, calculationFactor = 2 });
        });

        var first = Send(a);
        var second = Send(b);
        gate.Set();
        var responses = await Task.WhenAll(first, second);

        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order().ToArray());
        Assert.Equal(1, await VendorCount(name));
    }

    [Fact]
    public async Task Create_WritesCreatedHistoryEntryInSameTransaction_AndNoneForRefusedRequests()
    {
        using var client = Admin();
        var name = Unique("History");

        var response = await client.PostAsJsonAsync(Url, new { name, calculationFactor = 2.5 });
        var id = (await ReadJson(response)).GetProperty("id").GetGuid();

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT [Event], ActorId, ActorName, OccurredAt, Changes FROM HistoryEntries WHERE EntityType = 0 AND EntityId = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(CreatedEvent, reader.GetByte(0));
        Assert.Equal("11111111-1111-1111-1111-111111111111", reader.GetString(1));
        Assert.Equal("Test Person", reader.GetString(2));
        Assert.Equal(KilianFactory.FixedNow, reader.GetDateTimeOffset(3));
        using (var changes = JsonDocument.Parse(reader.GetString(4)))
        {
            var byField = changes.RootElement.EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
            Assert.Equal(name, byField["name"].GetProperty("new").GetString());
            Assert.Equal(JsonValueKind.Null, byField["name"].GetProperty("old").ValueKind);
            Assert.Equal(2.5m, byField["calculationFactor"].GetProperty("new").GetDecimal());
            Assert.True(byField["isActive"].GetProperty("new").GetBoolean());
        }

        Assert.False(await reader.ReadAsync());
        await reader.CloseAsync();

        var historyBefore = await HistoryCount("1 = 1");
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Url, new { name, calculationFactor = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Url, new { name = "", calculationFactor = 3 })).StatusCode);
        Assert.Equal(historyBefore, await HistoryCount("1 = 1"));
        Assert.Equal(1, await HistoryCount("EntityId = @id", p => p.AddWithValue("@id", id)));
    }

    [Fact]
    public async Task Create_BodyOver16KB_IsRefused_AndSavesNothing()
    {
        using var client = Admin();
        var name = Unique("Huge");
        var json = JsonSerializer.Serialize(new { name, calculationFactor = 2, notes = new string('x', 17 * 1024) });

        var response = await client.PostAsync(Url, Json(json));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, await VendorCount(name));
    }

    [Fact]
    public async Task Create_WithWrongContentType_Returns415()
    {
        using var client = Admin();
        var name = Unique("Plain");

        var response = await client.PostAsync(Url, Json($"{{\"name\":\"{name}\",\"calculationFactor\":2}}", "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, await VendorCount(name));
    }
}
