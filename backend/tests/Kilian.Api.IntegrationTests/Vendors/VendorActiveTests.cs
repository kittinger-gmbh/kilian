using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>PUT /api/vendors/{id}/active (US3; data-model.md, research R4, R7, R9).</summary>
public sealed class VendorActiveTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";
    private const byte DeactivatedEvent = 2; // VendorEvent.Deactivated
    private const byte ReactivatedEvent = 3; // VendorEvent.Reactivated

    private readonly KilianFactory _factory;

    public VendorActiveTests(KilianFactory factory) => _factory = factory;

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

    private async Task<Created> CreateVendor(HttpClient client, double factor = 2.5)
    {
        var name = Unique("Active");
        var response = await client.PostAsJsonAsync(Url, new { name, calculationFactor = factor });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Created(json.GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, bool isActive, string? ifMatch) =>
        Put(client, id, Json($"{{\"isActive\":{(isActive ? "true" : "false")}}}"), ifMatch);

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, HttpContent content, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}/active") { Content = content };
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

    private async Task<string> ListETag(HttpClient client, Guid id)
    {
        var list = await ReadJson(await client.GetAsync(Url));
        return list.EnumerateArray().Single(v => v.GetProperty("id").GetGuid() == id).GetProperty("etag").GetString()!;
    }

    [Fact]
    public async Task Deactivate_ThenReactivate_Return200WithNewETag_AndLeaveNameAndFactorUntouched()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client, 3.25);

        var off = await SetActive(client, vendor.Id, false, vendor.ETag);

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var offJson = await ReadJson(off);
        Assert.Equal(vendor.Id, offJson.GetProperty("id").GetGuid());
        Assert.Equal(vendor.Name, offJson.GetProperty("name").GetString());
        Assert.Equal(3.25m, offJson.GetProperty("calculationFactor").GetDecimal());
        Assert.False(offJson.GetProperty("isActive").GetBoolean());
        var offETag = off.Headers.ETag;
        Assert.NotNull(offETag);
        Assert.False(offETag.IsWeak);
        Assert.Matches("^\"[0-9A-F]{16}\"$", offETag.Tag);
        Assert.NotEqual(vendor.ETag, offETag.Tag);
        Assert.Equal(offETag.Tag, offJson.GetProperty("etag").GetString());
        Assert.Equal((vendor.Name, 3.25m, false), await Row(vendor.Id));

        var on = await SetActive(client, vendor.Id, true, offETag.Tag);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var onJson = await ReadJson(on);
        Assert.True(onJson.GetProperty("isActive").GetBoolean());
        Assert.Equal(vendor.Name, onJson.GetProperty("name").GetString());
        Assert.Equal(3.25m, onJson.GetProperty("calculationFactor").GetDecimal());
        Assert.NotEqual(offETag.Tag, on.Headers.ETag!.Tag);
        Assert.NotEqual(vendor.ETag, on.Headers.ETag!.Tag);
        Assert.Equal((vendor.Name, 3.25m, true), await Row(vendor.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingTheCurrentValue_Returns200WithUnchangedETag_AndNoHistoryEntry(bool current)
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var etag = vendor.ETag;
        if (!current)
        {
            var off = await SetActive(client, vendor.Id, false, vendor.ETag);
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            etag = off.Headers.ETag!.Tag;
        }

        var historyBefore = await HistoryCount(vendor.Id);

        var response = await SetActive(client, vendor.Id, current, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        var json = await ReadJson(response);
        Assert.Equal(etag, json.GetProperty("etag").GetString());
        Assert.Equal(current, json.GetProperty("isActive").GetBoolean());
        Assert.Equal(historyBefore, await HistoryCount(vendor.Id));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"isActive\":null}")]
    [InlineData("{\"isActive\":\"true\"}")]
    [InlineData("{\"isActive\":\"yes\"}")]
    [InlineData("{\"isActive\":1}")]
    [InlineData("{\"isActive\":0}")]
    [InlineData("{\"isActive\":[]}")]
    [InlineData("{\"isActive\":{}}")]
    [InlineData("{\"active\":false}")]
    public async Task MissingOrNonBooleanIsActive_Returns400Required_AndSavesNothing(string body)
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var response = await Put(client, vendor.Id, Json(body), vendor.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "isActive"));
        Assert.Equal((vendor.Name, 2.5m, true), await Row(vendor.Id));
        Assert.Equal(1, await HistoryCount(vendor.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task WithoutUsableIfMatch_Returns428_AndSavesNothing(string? ifMatch)
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var response = await SetActive(client, vendor.Id, false, ifMatch);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.Equal((vendor.Name, 2.5m, true), await Row(vendor.Id));
        Assert.Equal(1, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task UnknownId_Returns404_BeforeTheETagIsChecked()
    {
        using var client = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(client, Guid.NewGuid(), false, "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(client, Guid.NewGuid(), false, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(client, Guid.NewGuid(), true, "*")).StatusCode);
    }

    [Fact]
    public async Task WithStaleETag_Returns412_AndNothingChanges()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var off = await SetActive(client, vendor.Id, false, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var historyAfterFirst = await HistoryCount(vendor.Id);

        var stale = await SetActive(client, vendor.Id, true, vendor.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.False((await Row(vendor.Id)).IsActive);
        Assert.Equal(historyAfterFirst, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task ETagFromTheList_IsRefusedAfterAnotherChange_AndAcceptedWhenFresh()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var listETag = await ListETag(client, vendor.Id);
        Assert.Equal(vendor.ETag, listETag);

        var changeRequest = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{vendor.Id}")
        {
            Content = Json($"{{\"name\":\"{vendor.Name}\",\"calculationFactor\":4}}"),
        };
        changeRequest.Headers.TryAddWithoutValidation("If-Match", listETag);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(changeRequest)).StatusCode);

        var stale = await SetActive(client, vendor.Id, false, listETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.True((await Row(vendor.Id)).IsActive);

        var fresh = await SetActive(client, vendor.Id, false, await ListETag(client, vendor.Id));
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.False((await Row(vendor.Id)).IsActive);
    }

    [Fact]
    public async Task EachSuccessfulChange_WritesOneEntryWithIsActiveChange_AndRefusedRequestsWriteNone()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var off = await SetActive(client, vendor.Id, false, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var offETag = off.Headers.ETag!.Tag;
        var on = await SetActive(client, vendor.Id, true, offETag);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var onETag = on.Headers.ETag!.Tag;

        var countBefore = await HistoryCount(vendor.Id);
        Assert.Equal(3, countBefore);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await SetActive(client, vendor.Id, false, offETag)).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await SetActive(client, vendor.Id, false, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, vendor.Id, Json("{}"), onETag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetActive(client, Guid.NewGuid(), false, onETag)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, vendor.Id, true, onETag)).StatusCode); // no-op
        Assert.Equal(countBefore, await HistoryCount(vendor.Id));

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT [Event], ActorId, ActorName, Changes FROM HistoryEntries WHERE EntityType = 0 AND EntityId = @id AND [Event] IN (@off, @on) ORDER BY Id";
        command.Parameters.AddWithValue("@id", vendor.Id);
        command.Parameters.AddWithValue("@off", DeactivatedEvent);
        command.Parameters.AddWithValue("@on", ReactivatedEvent);
        await using var reader = await command.ExecuteReaderAsync();

        foreach (var (expectedEvent, oldValue, newValue) in new[]
                 {
                     (DeactivatedEvent, true, false),
                     (ReactivatedEvent, false, true),
                 })
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(expectedEvent, reader.GetByte(0));
            Assert.Equal("11111111-1111-1111-1111-111111111111", reader.GetString(1));
            Assert.Equal("Test Person", reader.GetString(2));
            using var changes = JsonDocument.Parse(reader.GetString(3));
            var only = Assert.Single(changes.RootElement.EnumerateArray());
            Assert.Equal("isActive", only.GetProperty("field").GetString());
            Assert.Equal(oldValue, only.GetProperty("old").GetBoolean());
            Assert.Equal(newValue, only.GetProperty("new").GetBoolean());
        }

        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task TwoSimultaneousRequestsWithSameETag_OneOkOnePreconditionFailed()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        using var a = Admin();
        using var b = Admin();
        using var gate = new ManualResetEventSlim(false);

        Task<HttpResponseMessage> Send(HttpClient c) => Task.Run(() =>
        {
            gate.Wait();
            return SetActive(c, vendor.Id, false, vendor.ETag);
        });

        var first = Send(a);
        var second = Send(b);
        gate.Set();
        var responses = await Task.WhenAll(first, second);

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.PreconditionFailed],
            responses.Select(r => r.StatusCode).Order().ToArray());
        Assert.False((await Row(vendor.Id)).IsActive);
        Assert.Equal(2, await HistoryCount(vendor.Id));
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task SetActive_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = Admin();
        var vendor = await CreateVendor(admin);
        using var client = _factory.CreateClientAs(caller);

        var response = await SetActive(client, vendor.Id, false, vendor.ETag);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected != HttpStatusCode.OK, (await Row(vendor.Id)).IsActive);
        Assert.Equal(expected == HttpStatusCode.OK ? 2 : 1, await HistoryCount(vendor.Id));
    }
}
