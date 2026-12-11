using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.DiscountLevels;

/// <summary>
/// <c>/api/discount-levels</c>: list, create, get, update and history (feature 015, US3; FR-017, research R12, data-model.md
/// validation codes). Concurrency: <c>If-Match</c> missing → 428, stale → 412 with nothing changed.
/// </summary>
public sealed class DiscountLevelEndpointTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/discount-levels";
    private const byte DiscountLevelType = 13; // HistoryEntityType.DiscountLevel

    private static int _sequence;

    private readonly KilianFactory _factory;

    public DiscountLevelEndpointTests(KilianFactory factory) => _factory = factory;

    /// <summary>A card number for a seeded customer (the CHECK constraint requires one unless anonymised); unique within the database.</summary>
    private static string NextCard() => "2147391" + Interlocked.Increment(ref _card).ToString("D6");

    private static int _card = 900000;

    private static string Unique(string prefix) => $"{prefix} {Interlocked.Increment(ref _sequence)} {Guid.NewGuid():N}";

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch = null, string? json = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = json is null ? null : Json(json) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, object body, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, JsonSerializer.Serialize(body)));

    private async Task<(Guid Id, string ETag)> Create(HttpClient client, string name, decimal percent)
    {
        var response = await client.PostAsJsonAsync(Url, new { name, percent });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    private async Task<T> Scalar<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    private async Task<(string Name, decimal Percent, bool IsDefault)> Row(Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, [Percent], IsDefault FROM DiscountLevels WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetDecimal(1), reader.GetBoolean(2));
    }

    private Task<int> HistoryCount(Guid id) =>
        Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {DiscountLevelType} AND EntityId = @id", ("@id", id));

    private Task<int> RowsNamed(string name) =>
        Scalar<int>("SELECT COUNT(*) FROM DiscountLevels WHERE Name = @name", ("@name", name));

    [Fact]
    public async Task List_OrdersByName_AndCountsCustomersPerLevel()
    {
        using var client = Admin();
        var (bId, _) = await Create(client, Unique("Liste B"), 3m);
        var (aId, _) = await Create(client, Unique("Liste A"), 4m);
        // The name "A" sorts before "B" although it was created second.
        await CustomerTestData.SeedCustomerAsync(_factory, cardEan: NextCard(), discountLevelId: aId);
        await CustomerTestData.SeedCustomerAsync(_factory, cardEan: NextCard(), discountLevelId: aId);

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ReadJson(response)).EnumerateArray().ToList();
        var a = items.Single(item => item.GetProperty("id").GetGuid() == aId);
        var b = items.Single(item => item.GetProperty("id").GetGuid() == bId);
        Assert.True(items.IndexOf(a) < items.IndexOf(b));
        Assert.Equal(2, a.GetProperty("customerCount").GetInt32());
        Assert.Equal(0, b.GetProperty("customerCount").GetInt32());
        Assert.Equal(4m, a.GetProperty("percent").GetDecimal());
        Assert.False(a.GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task Create_Returns201_WithLocationETagTrimmedValuesAndHistory()
    {
        using var client = Admin();
        var name = Unique("Stammkunde");

        var response = await client.PostAsJsonAsync(Url, new { name = $"  {name}  ", percent = 5.5 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        var id = json.GetProperty("id").GetGuid();
        Assert.EndsWith($"/api/discount-levels/{id}", response.Headers.Location!.ToString());
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.Equal(5.5m, json.GetProperty("percent").GetDecimal());
        Assert.False(json.GetProperty("isDefault").GetBoolean());
        Assert.Equal(0, json.GetProperty("customerCount").GetInt32());
        Assert.False(json.TryGetProperty("etag", out _), "the ETag is a header; the body carries no etag property");
        Assert.Matches("^\"[0-9A-F]{16}\"$", response.Headers.ETag!.Tag);
        Assert.Equal((name, 5.5m, false), await Row(id));
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Create_AcceptsZeroAndHundredPercent()
    {
        using var client = Admin();

        var (zeroId, _) = await Create(client, Unique("Null"), 0m);
        var (hundredId, _) = await Create(client, Unique("Voll"), 100m);

        Assert.Equal(0m, (await Row(zeroId)).Percent);
        Assert.Equal(100m, (await Row(hundredId)).Percent);
    }

    [Theory]
    [InlineData("{}", "required", "required")]
    [InlineData("{\"name\":\"   \",\"percent\":5}", "required", null)]
    [InlineData("{\"percent\":5}", "required", null)]
    [InlineData("{\"name\":\"x\",\"percent\":-0.01}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"percent\":100.01}", null, "outOfRange")]
    [InlineData("{\"name\":\"x\",\"percent\":5.555}", null, "tooManyDecimals")]
    [InlineData("{\"name\":\"x\",\"percent\":\"abc\"}", null, "required")]
    public async Task Create_ReportsErrorCodePerField_AndSavesNothing(string body, string? nameCode, string? percentCode)
    {
        using var client = Admin();

        var response = await client.SendAsync(Request(HttpMethod.Post, Url, json: body));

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

        if (percentCode is null)
        {
            Assert.False(errors.TryGetProperty("percent", out _));
        }
        else
        {
            Assert.Equal([percentCode], Errors(problem, "percent"));
        }
    }

    [Fact]
    public async Task Create_NameLongerThan100Characters_IsTooLong_And100IsAccepted()
    {
        using var client = Admin();
        var tooLong = new string('x', 101);
        var exact = new string('y', 68) + Guid.NewGuid().ToString("N");
        Assert.Equal(100, exact.Length);

        var refused = await client.PostAsJsonAsync(Url, new { name = tooLong, percent = 5 });
        var accepted = await client.PostAsJsonAsync(Url, new { name = exact, percent = 5 });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(refused), "name"));
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    [Fact]
    public async Task Create_DuplicateNameIgnoringCapitalisationAndSpaces_IsRefused_AndSavesNothing()
    {
        using var client = Admin();
        var name = Unique("Dublette");
        await Create(client, name, 5m);

        var response = await client.PostAsJsonAsync(Url, new { name = $"  {name.ToUpperInvariant()} ", percent = 7m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        Assert.Equal(1, await RowsNamed(name));
    }

    [Fact]
    public async Task Get_ReturnsLevelWithETag_AndUnknownIdIs404()
    {
        using var client = Admin();
        var name = Unique("Lesen");
        var (id, etag) = await Create(client, name, 12.25m);

        var response = await client.GetAsync($"{Url}/{id}");
        var missing = await client.GetAsync($"{Url}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        var json = await ReadJson(response);
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.Equal(12.25m, json.GetProperty("percent").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Update_WithIfMatch_ChangesValues_ReturnsNewETag_AndRecordsChangedFields()
    {
        using var client = Admin();
        var (id, etag) = await Create(client, Unique("Vorher"), 5m);
        var newName = Unique("Nachher");

        var response = await Put(client, id, new { name = $"  {newName}  ", percent = 7.25 }, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        var json = await ReadJson(response);
        Assert.Equal(newName, json.GetProperty("name").GetString());
        Assert.Equal(7.25m, json.GetProperty("percent").GetDecimal());
        Assert.Equal((newName, 7.25m, false), await Row(id));

        var history = await ReadJson(await client.GetAsync($"{Url}/{id}/history"));
        var newest = history.EnumerateArray().First().GetProperty("changes").EnumerateArray().ToList();
        Assert.Contains(newest, change => change.GetProperty("field").GetString() == "name");
        Assert.Contains(newest, change => change.GetProperty("field").GetString() == "percent" && change.GetProperty("new").GetDecimal() == 7.25m);
        Assert.DoesNotContain(newest, change => change.GetProperty("field").GetString() == "isDefault");
    }

    [Fact]
    public async Task Update_WithoutIfMatch_Returns428_AndChangesNothing()
    {
        using var client = Admin();
        var name = Unique("Ohne");
        var (id, _) = await Create(client, name, 5m);

        var response = await Put(client, id, new { name = Unique("Geaendert"), percent = 9 }, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal((name, 5m, false), await Row(id));
    }

    [Fact]
    public async Task Update_WithStaleETag_Returns412_AndTheCurrentStateIsKept()
    {
        using var client = Admin();
        var (id, etag) = await Create(client, Unique("Stale"), 5m);
        var current = Unique("Aktuell");
        Assert.Equal(HttpStatusCode.OK, (await Put(client, id, new { name = current, percent = 6 }, etag)).StatusCode);
        var historyAfterFirst = await HistoryCount(id);

        var stale = await Put(client, id, new { name = Unique("Veraltet"), percent = 9 }, etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal((current, 6m, false), await Row(id));
        Assert.Equal(historyAfterFirst, await HistoryCount(id));
        var read = await ReadJson(await client.GetAsync($"{Url}/{id}"));
        Assert.Equal(current, read.GetProperty("name").GetString());
        Assert.Equal(6m, read.GetProperty("percent").GetDecimal());
    }

    [Fact]
    public async Task Update_UnknownId_Returns404()
    {
        using var client = Admin();

        var response = await Put(client, Guid.NewGuid(), new { name = Unique("Fremd"), percent = 5 }, "\"0000000000000001\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_InvalidPercentOrDuplicateName_IsRefused_AndChangesNothing()
    {
        using var client = Admin();
        var firstName = Unique("Erster");
        await Create(client, firstName, 5m);
        var (id, etag) = await Create(client, Unique("Zweiter"), 5m);
        var before = await Row(id);

        var badPercent = await Put(client, id, new { name = before.Name, percent = 101 }, etag);
        var duplicate = await Put(client, id, new { name = firstName.ToLowerInvariant(), percent = 5 }, etag);

        Assert.Equal(HttpStatusCode.BadRequest, badPercent.StatusCode);
        Assert.Equal(["outOfRange"], Errors(await ReadJson(badPercent), "percent"));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(duplicate), "name"));
        Assert.Equal(before, await Row(id));
    }

    [Fact]
    public async Task Update_WithoutChange_KeepsETag_AndWritesNoHistory()
    {
        using var client = Admin();
        var name = Unique("Unveraendert");
        var (id, etag) = await Create(client, name, 5m);
        var historyBefore = await HistoryCount(id);

        var response = await Put(client, id, new { name, percent = 5 }, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        Assert.Equal(historyBefore, await HistoryCount(id));
    }

    [Fact]
    public async Task History_ListsCreatedAndChanged_NewestFirst_AndUnknownIdIs404()
    {
        using var client = Admin();
        var (id, etag) = await Create(client, Unique("Verlauf"), 5m);
        Assert.Equal(HttpStatusCode.OK, (await Put(client, id, new { name = Unique("Verlauf neu"), percent = 8 }, etag)).StatusCode);

        var response = await client.GetAsync($"{Url}/{id}/history");
        var unknown = await client.GetAsync($"{Url}/{Guid.NewGuid()}/history");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJson(response)).EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal("changed", entries[0].GetProperty("event").GetString(), ignoreCase: true);
        Assert.Equal("created", entries[1].GetProperty("event").GetString(), ignoreCase: true);
        var created = entries[1].GetProperty("changes").EnumerateArray().ToList();
        Assert.Contains(created, change => change.GetProperty("field").GetString() == "percent" && change.GetProperty("new").GetDecimal() == 5m);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
