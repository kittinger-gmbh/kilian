using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.TaxRates;

/// <summary>Tax-rate list, create, active and delete (US1; data-model.md, research R3, R4, R5, R7).</summary>
public sealed class TaxRateTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/tax-rates";
    private const byte TaxRateType = 1; // HistoryEntityType.TaxRate

    private static int _next = 2000;

    private readonly KilianFactory _factory;

    public TaxRateTests(KilianFactory factory) => _factory = factory;

    private sealed record Created(Guid Id, decimal Percentage, string ETag);

    /// <summary>A percentage no other test of this class uses (the value is unique per database).</summary>
    private static decimal Unique() => 1m + (Interlocked.Increment(ref _next) % 8000 / 100m);

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static StringContent Json(string json, string mediaType = "application/json") => new(json, Encoding.UTF8, mediaType);

    private static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, string body, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", ifMatch, Json(body)));

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, bool isActive, string? ifMatch) =>
        SetActive(client, id, isActive ? "{\"isActive\":true}" : "{\"isActive\":false}", ifMatch);

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", ifMatch));

    private async Task<Created> CreateRate(HttpClient client, decimal? percentage = null)
    {
        percentage ??= Unique();
        var response = await client.PostAsJsonAsync(Url, new { percentage });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Created(json.GetProperty("id").GetGuid(), percentage.Value, response.Headers.ETag!.Tag);
    }

    private async Task<T> Scalar<T>(string sql, Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private Task<int> HistoryCount(Guid id) =>
        Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {TaxRateType} AND EntityId = @id", id);

    private Task<int> RateCount(Guid id) => Scalar<int>("SELECT COUNT(*) FROM TaxRates WHERE Id = @id", id);

    private async Task InsertAccount(Guid taxRateId, short number)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, @rate, 1)";
        command.Parameters.AddWithValue("@id", Guid.NewGuid());
        command.Parameters.AddWithValue("@n", number);
        command.Parameters.AddWithValue("@name", $"Account {number} {Guid.NewGuid():N}");
        command.Parameters.AddWithValue("@rate", taxRateId);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<JsonElement> History(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    // ---- POST ----

    [Fact]
    public async Task Create_Returns201WithLocationETagAndAnActiveRate()
    {
        using var client = Admin();
        var percentage = Unique();

        var response = await client.PostAsJsonAsync(Url, new { percentage });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal($"/api/tax-rates/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal(percentage, json.GetProperty("percentage").GetDecimal());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        Assert.Equal(0, json.GetProperty("proceedsAccountCount").GetInt32());
        Assert.False(response.Headers.ETag!.IsWeak);
        Assert.Matches("^\"[0-9A-F]{16}\"$", response.Headers.ETag.Tag);
        Assert.Equal(response.Headers.ETag.Tag, json.GetProperty("etag").GetString());
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task Create_WritesOneCreatedEntry_WithPercentageAndIsActive()
    {
        using var client = Admin();
        var rate = await CreateRate(client, 7.5m);

        var entries = (await History(client, rate.Id)).EnumerateArray().ToArray();

        var entry = Assert.Single(entries);
        Assert.Equal("Created", entry.GetProperty("event").GetString());
        var changes = entry.GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["percentage", "isActive", "rksvCategory"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal(7.5m, changes[0].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.Null, changes[0].GetProperty("old").ValueKind);
        Assert.True(changes[1].GetProperty("new").GetBoolean());
    }

    [Theory]
    [InlineData("{}", "required")]
    [InlineData("{\"percentage\":null}", "required")]
    [InlineData("{\"percentage\":\"20\"}", "required")]
    [InlineData("{\"percentage\":true}", "required")]
    [InlineData("{\"percentage\":-0.01}", "outOfRange")]
    [InlineData("{\"percentage\":100.01}", "outOfRange")]
    [InlineData("{\"percentage\":7.555}", "tooManyDecimals")]
    public async Task Create_InvalidPercentage_Returns400WithCode_AndSavesNothing(string body, string code)
    {
        using var client = Admin();
        var before = await ReadJson(await client.GetAsync(Url));

        var response = await client.PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), "percentage"));
        var after = await ReadJson(await client.GetAsync(Url));
        Assert.Equal(before.GetArrayLength(), after.GetArrayLength());
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("not json")]
    public async Task Create_BodyThatIsNotAnObject_Returns400InvalidBody(string body)
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidBody"], Errors(await ReadJson(response), ""));
    }

    [Fact]
    public async Task Create_WithOtherContentType_Returns415()
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json("{\"percentage\":5}", "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Create_DuplicateOfAnActiveAndOfADeactivatedRate_Returns409_ForTwentyAndTwentyPointZeroZero()
    {
        using var client = Admin();
        var rate = await CreateRate(client, 20m);

        await AssertDuplicate(client);

        var off = await SetActive(client, rate.Id, false, rate.ETag);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        await AssertDuplicate(client);
    }

    private static async Task AssertDuplicate(HttpClient client)
    {
        foreach (var body in new[] { "{\"percentage\":20}", "{\"percentage\":20.00}" })
        {
            var response = await client.PostAsync(Url, Json(body));

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(["duplicate"], Errors(await ReadJson(response), "percentage"));
        }
    }

    [Fact]
    public async Task Create_Duplicate_WritesNoHistoryEntry()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        var response = await client.PostAsJsonAsync(Url, new { percentage = rate.Percentage });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, await HistoryCount(rate.Id));
    }

    // ---- GET list / item ----

    [Fact]
    public async Task List_IsSortedByPercentageDescending_WithAccountCountAndETag()
    {
        using var client = Admin();
        var low = await CreateRate(client, 0.07m);
        var high = await CreateRate(client, 99.5m);
        var mid = await CreateRate(client, 13.25m);
        await InsertAccount(mid.Id, 4101);
        await InsertAccount(mid.Id, 4102);

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ReadJson(response)).EnumerateArray().ToArray();
        var percentages = items.Select(i => i.GetProperty("percentage").GetDecimal()).ToArray();
        Assert.Equal(percentages.OrderByDescending(p => p), percentages);
        var ids = items.Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.True(ids.IndexOf(high.Id) < ids.IndexOf(mid.Id));
        Assert.True(ids.IndexOf(mid.Id) < ids.IndexOf(low.Id));
        var midItem = items.Single(i => i.GetProperty("id").GetGuid() == mid.Id);
        Assert.Equal(2, midItem.GetProperty("proceedsAccountCount").GetInt32());
        Assert.Equal(mid.ETag, midItem.GetProperty("etag").GetString());
        Assert.Equal(0, items.Single(i => i.GetProperty("id").GetGuid() == low.Id).GetProperty("proceedsAccountCount").GetInt32());
    }

    [Fact]
    public async Task Get_ReturnsTheRateWithETag_AndUnknownIdIs404()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        var response = await client.GetAsync($"{Url}/{rate.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(rate.ETag, response.Headers.ETag!.Tag);
        var json = await ReadJson(response);
        Assert.Equal(rate.Percentage, json.GetProperty("percentage").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    // ---- PUT active ----

    [Fact]
    public async Task SetActive_Deactivate_ThenReactivate_ReturnNewETags_AndOneEntryEach()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        var off = await SetActive(client, rate.Id, false, rate.ETag);

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var offJson = await ReadJson(off);
        Assert.False(offJson.GetProperty("isActive").GetBoolean());
        Assert.Equal(rate.Percentage, offJson.GetProperty("percentage").GetDecimal());
        Assert.NotEqual(rate.ETag, off.Headers.ETag!.Tag);
        Assert.Equal(off.Headers.ETag.Tag, offJson.GetProperty("etag").GetString());

        var on = await SetActive(client, rate.Id, true, off.Headers.ETag.Tag);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await ReadJson(on)).GetProperty("isActive").GetBoolean());
        Assert.NotEqual(off.Headers.ETag.Tag, on.Headers.ETag!.Tag);

        var events = (await History(client, rate.Id)).EnumerateArray().ToArray();
        Assert.Equal(["Reactivated", "Deactivated", "Created"], events.Select(e => e.GetProperty("event").GetString()!));
        foreach (var entry in events.Take(2))
        {
            var change = Assert.Single(entry.GetProperty("changes").EnumerateArray());
            Assert.Equal("isActive", change.GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task SetActive_ToTheCurrentStatus_IsANoOp_SameETag_NoEntry()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        var response = await SetActive(client, rate.Id, true, rate.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(rate.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(1, await HistoryCount(rate.Id));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"isActive\":null}")]
    [InlineData("{\"isActive\":\"true\"}")]
    [InlineData("{\"isActive\":1}")]
    public async Task SetActive_WithoutABoolean_Returns400Required(string body)
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        var response = await SetActive(client, rate.Id, body, rate.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "isActive"));
        Assert.Equal(1, await HistoryCount(rate.Id));
    }

    [Fact]
    public async Task SetActive_ChecksExistenceThenIfMatchPresenceThenValue_AndRefusalsChangeNothing()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(client, Guid.NewGuid(), false, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await SetActive(client, rate.Id, false, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await SetActive(client, rate.Id, false, "*")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await SetActive(client, rate.Id, false, "\"0000000000000000\"")).StatusCode);

        var current = await ReadJson(await client.GetAsync($"{Url}/{rate.Id}"));
        Assert.True(current.GetProperty("isActive").GetBoolean());
        Assert.Equal(rate.ETag, current.GetProperty("etag").GetString());
        Assert.Equal(1, await HistoryCount(rate.Id));
    }

    // ---- DELETE ----

    [Fact]
    public async Task Delete_Returns204_AndWritesOneDeletedEntry_ThatOutlivesTheRate()
    {
        using var client = Admin();
        var rate = await CreateRate(client, 4.4m);

        var response = await Delete(client, rate.Id, rate.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await RateCount(rate.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{rate.Id}")).StatusCode);
        var entries = (await History(client, rate.Id)).EnumerateArray().ToArray();
        Assert.Equal(["Deleted", "Created"], entries.Select(e => e.GetProperty("event").GetString()!));
        var changes = entries[0].GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["percentage", "isActive", "rksvCategory"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal(4.4m, changes[0].GetProperty("old").GetDecimal());
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
    }

    [Fact]
    public async Task Delete_OfAUsedRate_Returns409InUseWithCount_AndChangesNothing()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        await InsertAccount(rate.Id, 4201);
        await InsertAccount(rate.Id, 4202);
        await InsertAccount(rate.Id, 4203);

        var response = await Delete(client, rate.Id, rate.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(3, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await RateCount(rate.Id));
        Assert.Equal(1, await HistoryCount(rate.Id));
    }

    [Fact]
    public async Task Delete_ChecksExistenceThenIfMatchPresenceThenValue()
    {
        using var client = Admin();
        var rate = await CreateRate(client);

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, Guid.NewGuid(), null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Delete(client, rate.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Delete(client, rate.Id, "\"0000000000000000\"")).StatusCode);

        Assert.Equal(1, await RateCount(rate.Id));
        Assert.Equal(1, await HistoryCount(rate.Id));
    }

    [Fact]
    public async Task Delete_WithAStaleETag_AfterAChange_Returns412()
    {
        using var client = Admin();
        var rate = await CreateRate(client);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, rate.Id, false, rate.ETag)).StatusCode);

        var response = await Delete(client, rate.Id, rate.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(1, await RateCount(rate.Id));
    }

    [Fact]
    public async Task History_OfAnUnknownId_Is404()
    {
        using var client = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}/history")).StatusCode);
    }
}
