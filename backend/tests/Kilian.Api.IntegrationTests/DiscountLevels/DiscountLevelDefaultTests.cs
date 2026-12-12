using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.DiscountLevels;

/// <summary>
/// <c>PUT /api/discount-levels/{id}/default</c> (feature 015, US3; FR-018): at most one default, marking another level moves the mark,
/// the mark can be cleared; the filtered unique index and one transaction keep it so under a race. Every change writes history.
/// </summary>
public sealed class DiscountLevelDefaultTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/discount-levels";
    private const byte DiscountLevelType = 13; // HistoryEntityType.DiscountLevel

    private readonly KilianFactory _factory;

    public DiscountLevelDefaultTests(KilianFactory factory) => _factory = factory;

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch, string? json)
    {
        var request = new HttpRequestMessage(method, url) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static Task<HttpResponseMessage> SetDefault(HttpClient client, Guid id, bool isDefault, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/default", ifMatch, $"{{\"isDefault\":{(isDefault ? "true" : "false")}}}"));

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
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

    private Task<int> DefaultCount() => Scalar<int>("SELECT COUNT(*) FROM DiscountLevels WHERE IsDefault = 1");

    private Task<bool> IsDefault(Guid id) => Scalar<bool>("SELECT IsDefault FROM DiscountLevels WHERE Id = @id", ("@id", id));

    private Task<int> HistoryCount(Guid id) =>
        Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {DiscountLevelType} AND EntityId = @id", ("@id", id));

    /// <summary>Clears every default (the database is shared by the tests of this class) and seeds a level; returns it with its ETag.</summary>
    private async Task<(Guid Id, string ETag)> Level(bool isDefault = false)
    {
        if (isDefault)
        {
            await using var connection = new SqlConnection(_factory.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE DiscountLevels SET IsDefault = 0 WHERE IsDefault = 1";
            await command.ExecuteNonQueryAsync();
        }

        var id = await CustomerTestData.SeedDiscountLevelAsync(_factory, isDefault: isDefault);
        using var client = Admin();
        var response = await client.GetAsync($"{Url}/{id}");
        return (id, response.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Mark_SetsTheDefault_Returns200WithNewETag_AndWritesHistory()
    {
        using var client = Admin();
        var (id, etag) = await Level();

        var response = await SetDefault(client, id, true, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        var json = await ReadJson(response);
        Assert.True(json.GetProperty("isDefault").GetBoolean());
        Assert.True(await IsDefault(id));
        var history = await ReadJson(await client.GetAsync($"{Url}/{id}/history"));
        var changes = history.EnumerateArray().First().GetProperty("changes").EnumerateArray().ToList();
        var change = Assert.Single(changes);
        Assert.Equal("isDefault", change.GetProperty("field").GetString());
    }

    [Fact]
    public async Task Mark_AnotherLevel_MovesTheDefault_AndBothLevelsGetHistory()
    {
        using var client = Admin();
        var (oldId, _) = await Level(isDefault: true);
        var (newId, newETag) = await Level();
        var oldHistory = await HistoryCount(oldId);

        var response = await SetDefault(client, newId, true, newETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await IsDefault(newId));
        Assert.False(await IsDefault(oldId));
        Assert.Equal(1, await DefaultCount());
        Assert.Equal(oldHistory + 1, await HistoryCount(oldId));
        Assert.Equal(1, await HistoryCount(newId));
    }

    [Fact]
    public async Task Clear_RemovesTheDefault_SoNoLevelIsDefault()
    {
        using var client = Admin();
        var (id, etag) = await Level(isDefault: true);

        var response = await SetDefault(client, id, false, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadJson(response)).GetProperty("isDefault").GetBoolean());
        Assert.Equal(0, await DefaultCount());
        Assert.Equal(1, await HistoryCount(id));
    }

    [Fact]
    public async Task SettingTheCurrentState_ChangesNothing_NoHistory_SameETag()
    {
        using var client = Admin();
        var (id, etag) = await Level(isDefault: true);

        var response = await SetDefault(client, id, true, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        Assert.Equal(0, await HistoryCount(id));
    }

    [Fact]
    public async Task Mark_WithoutIfMatch_Is428_WithStaleIfMatch_Is412_UnknownId_Is404_AndNothingChanges()
    {
        using var client = Admin();
        var (id, etag) = await Level();

        var missing = await SetDefault(client, id, true, null);
        var stale = await SetDefault(client, id, true, "\"0000000000000000\"");
        var unknown = await SetDefault(client, Guid.NewGuid(), true, etag);

        Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.False(await IsDefault(id));
        Assert.Equal(0, await HistoryCount(id));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"isDefault\":\"yes\"}")]
    [InlineData("{\"isDefault\":null}")]
    public async Task Mark_WithoutBooleanIsDefault_Is400_AndNothingChanges(string body)
    {
        using var client = Admin();
        var (id, etag) = await Level();

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/default", etag, body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await IsDefault(id));
    }

    [Fact]
    public async Task Mark_ByUser_Is403()
    {
        var (id, etag) = await Level();
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await SetDefault(user, id, true, etag);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await IsDefault(id));
    }

    [Fact]
    public async Task ParallelMarks_LeaveExactlyOneDefault()
    {
        using var client = Admin();
        await Level(isDefault: true);
        var levels = new List<(Guid Id, string ETag)>();
        for (var i = 0; i < 6; i++)
        {
            levels.Add(await Level());
        }

        var responses = await Task.WhenAll(levels.Select(level => SetDefault(client, level.Id, true, level.ETag)));

        // Each request ends 200 (it won the turn) and none ends in a server error: the unique index never surfaces.
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(1, await DefaultCount());
        var defaults = await Scalar<int>(
            "SELECT COUNT(*) FROM DiscountLevels WHERE IsDefault = 1 AND Id IN (" + string.Join(",", levels.Select((_, i) => $"@p{i}")) + ")",
            levels.Select((level, i) => ($"@p{i}", (object)level.Id)).ToArray());
        Assert.Equal(1, defaults);
    }
}
