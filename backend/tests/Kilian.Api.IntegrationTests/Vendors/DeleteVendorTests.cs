using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>DELETE /api/vendors/{id} (US4; FR-009, FR-012a; data-model.md, research R4, R7, R8).</summary>
public sealed class DeleteVendorTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";
    private const byte DeletedEvent = 4; // VendorEvent.Deleted

    private readonly KilianFactory _factory;
    private readonly ArticleApi _articles;
    private readonly StockApi _stock;

    public DeleteVendorTests(KilianFactory factory)
    {
        _factory = factory;
        _articles = new ArticleApi(factory);
        _stock = new StockApi(factory);
    }

    private sealed record Created(Guid Id, string Name, string ETag);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private async Task<Created> CreateVendor(HttpClient client, string? name = null, double factor = 2.5)
    {
        name ??= Unique("Delete");
        var response = await client.PostAsJsonAsync(Url, new { name, calculationFactor = factor });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Created(json.GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"{Url}/{id}");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Update(HttpClient client, Guid id, string name, double factor, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { name, calculationFactor = factor }), Encoding.UTF8, "application/json"),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Deactivate(HttpClient client, Guid id, string ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}/active")
        {
            Content = new StringContent("{\"isActive\":false}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return client.SendAsync(request);
    }

    private async Task<long> Scalar(string sql, Guid id)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private Task<long> RowCount(Guid id) => Scalar("SELECT COUNT_BIG(*) FROM Vendors WHERE Id = @id", id);

    private Task<long> HistoryCount(Guid id) =>
        Scalar("SELECT COUNT_BIG(*) FROM HistoryEntries WHERE EntityType = 0 AND EntityId = @id", id);

    private static async Task<bool> InList(HttpClient client, Guid id)
    {
        var list = await ReadJson(await client.GetAsync(Url));
        return list.EnumerateArray().Any(v => v.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Delete_Returns204_AndTheVendorIsGoneFromListAndGet()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        Assert.True(await InList(client, vendor.Id));

        var response = await Delete(client, vendor.Id, vendor.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.False(await InList(client, vendor.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{vendor.Id}")).StatusCode);
        Assert.Equal(0, await RowCount(vendor.Id));
    }

    [Fact]
    public async Task DeletedName_CanBeUsedAgain_AndTheNewVendorGetsANewId()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, vendor.Id, vendor.ETag)).StatusCode);

        var again = await client.PostAsJsonAsync(Url, new { name = vendor.Name, calculationFactor = 4 });

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        var json = await ReadJson(again);
        Assert.NotEqual(vendor.Id, json.GetProperty("id").GetGuid());
        Assert.Equal(vendor.Name, json.GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{vendor.Id}")).StatusCode);
        Assert.Equal(1, await RowCount(json.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Delete_WritesDeletedEntryWithOldValues_AndHistoryRemainsAvailable()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client, factor: 3.25);
        var before = await HistoryCount(vendor.Id);
        Assert.Equal(1, before);

        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, vendor.Id, vendor.ETag)).StatusCode);

        Assert.Equal(before + 1, await HistoryCount(vendor.Id));
        var response = await client.GetAsync($"{Url}/{vendor.Id}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJson(response)).EnumerateArray().ToList();
        Assert.Equal(["Deleted", "Created"], entries.Select(e => e.GetProperty("event").GetString()!).ToArray());

        var deleted = entries[0];
        Assert.Equal("Test Person", deleted.GetProperty("by").GetString());
        Assert.True(deleted.TryGetProperty("occurredAt", out var at));
        Assert.True(at.TryGetDateTimeOffset(out _));
        var changes = deleted.GetProperty("changes").EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal(["calculationFactor", "isActive", "name"], changes.Keys.Order().ToArray());
        Assert.Equal(vendor.Name, changes["name"].GetProperty("old").GetString());
        Assert.Equal(3.25m, changes["calculationFactor"].GetProperty("old").GetDecimal());
        Assert.True(changes["isActive"].GetProperty("old").GetBoolean());
        foreach (var change in changes.Values)
        {
            Assert.Equal(JsonValueKind.Null, change.GetProperty("new").ValueKind);
        }
    }

    [Fact]
    public async Task Delete_WritesTheEntryWithTheActorStoredOnTheRow()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, vendor.Id, vendor.ETag)).StatusCode);

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ActorId, ActorName FROM HistoryEntries WHERE EntityType = 0 AND EntityId = @id AND [Event] = @e";
        command.Parameters.AddWithValue("@id", vendor.Id);
        command.Parameters.AddWithValue("@e", DeletedEvent);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("11111111-1111-1111-1111-111111111111", reader.GetString(0));
        Assert.Equal("Test Person", reader.GetString(1));
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task DeactivatedVendor_CanBeDeleted()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var off = await Deactivate(client, vendor.Id, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        var response = await Delete(client, vendor.Id, off.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await RowCount(vendor.Id));
        var entries = (await ReadJson(await client.GetAsync($"{Url}/{vendor.Id}/history"))).EnumerateArray().ToList();
        Assert.Equal("Deleted", entries[0].GetProperty("event").GetString());
        var isActive = entries[0].GetProperty("changes").EnumerateArray()
            .Single(c => c.GetProperty("field").GetString() == "isActive");
        Assert.False(isActive.GetProperty("old").GetBoolean());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task WithoutUsableIfMatch_Returns428_AndTheVendorRemains(string? ifMatch)
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);

        var response = await Delete(client, vendor.Id, ifMatch);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.Equal(1, await RowCount(vendor.Id));
        Assert.Equal(1, await HistoryCount(vendor.Id));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{Url}/{vendor.Id}")).StatusCode);
    }

    [Fact]
    public async Task UnknownId_Returns404_BeforeTheETagIsChecked()
    {
        using var client = Admin();

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, Guid.NewGuid(), "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, Guid.NewGuid(), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, Guid.NewGuid(), "*")).StatusCode);
    }

    [Fact]
    public async Task AlreadyDeletedVendor_Returns404_ForEveryIfMatch_AndWritesNoSecondEntry()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, vendor.Id, vendor.ETag)).StatusCode);
        var history = await HistoryCount(vendor.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, vendor.Id, vendor.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, vendor.Id, "\"0000000000000001\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, vendor.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, vendor.Id, "*")).StatusCode);

        Assert.Equal(history, await HistoryCount(vendor.Id));
    }

    [Fact]
    public async Task WithStaleETag_Returns412_AndTheVendorRemainsWithoutNewHistory()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var changed = await Update(client, vendor.Id, Unique("Renamed"), 3, vendor.ETag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var history = await HistoryCount(vendor.Id);

        var stale = await Delete(client, vendor.Id, vendor.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(1, await RowCount(vendor.Id));
        Assert.Equal(history, await HistoryCount(vendor.Id));
        Assert.True(await InList(client, vendor.Id));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{Url}/{vendor.Id}")).StatusCode);

        var fresh = await Delete(client, vendor.Id, changed.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NoContent, fresh.StatusCode);
    }

    [Fact]
    public async Task DeleteRacingAnUpdateWithTheSameETag_ExactlyOneWins_AndHistoryIsConsistent()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var newName = Unique("Raced");
        using var a = Admin();
        using var b = Admin();
        using var gate = new ManualResetEventSlim(false);

        Task<HttpResponseMessage> Send(Func<Task<HttpResponseMessage>> action) => Task.Run(() =>
        {
            gate.Wait();
            return action();
        });

        var delete = Send(() => Delete(a, vendor.Id, vendor.ETag));
        var update = Send(() => Update(b, vendor.Id, newName, 4, vendor.ETag));
        gate.Set();
        var deleteResponse = await delete;
        var updateResponse = await update;

        var historyAfter = await HistoryCount(vendor.Id);
        if (deleteResponse.StatusCode == HttpStatusCode.NoContent)
        {
            Assert.Contains(updateResponse.StatusCode, new[] { HttpStatusCode.PreconditionFailed, HttpStatusCode.NotFound });
            Assert.Equal(0, await RowCount(vendor.Id));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{vendor.Id}")).StatusCode);
            Assert.Equal(2, historyAfter); // Created, Deleted
        }
        else
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, deleteResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
            Assert.Equal(1, await RowCount(vendor.Id));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{Url}/{vendor.Id}")).StatusCode);
            Assert.Equal(2, historyAfter); // Created, Changed
        }

        var events = (await ReadJson(await client.GetAsync($"{Url}/{vendor.Id}/history"))).EnumerateArray()
            .Select(e => e.GetProperty("event").GetString()!).ToArray();
        Assert.Equal(2, events.Length);
        Assert.Equal(1, events.Count(e => e is "Deleted" or "Changed"));
    }

    [Fact]
    public async Task TwoSimultaneousDeletesWithSameETag_OneSucceeds_AndOnlyOneDeletedEntryExists()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        using var a = Admin();
        using var b = Admin();
        using var gate = new ManualResetEventSlim(false);

        Task<HttpResponseMessage> Send(HttpClient c) => Task.Run(() =>
        {
            gate.Wait();
            return Delete(c, vendor.Id, vendor.ETag);
        });

        var first = Send(a);
        var second = Send(b);
        gate.Set();
        var responses = await Task.WhenAll(first, second);

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.All(
            responses.Where(r => r.StatusCode != HttpStatusCode.NoContent),
            r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.PreconditionFailed, HttpStatusCode.NotFound }));
        Assert.Equal(0, await RowCount(vendor.Id));
        Assert.Equal(2, await HistoryCount(vendor.Id));
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.NoContent)]
    public async Task Delete_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = Admin();
        var vendor = await CreateVendor(admin);
        using var client = _factory.CreateClientAs(caller);

        var response = await Delete(client, vendor.Id, vendor.ETag);

        Assert.Equal(expected, response.StatusCode);
        var deleted = expected == HttpStatusCode.NoContent;
        Assert.Equal(deleted ? 0 : 1, await RowCount(vendor.Id));
        Assert.Equal(deleted ? 2 : 1, await HistoryCount(vendor.Id));
    }

    // ---- Articles (US6; research R9): a vendor with articles of any status is refused with hasArticles ----

    [Fact]
    public async Task Delete_VendorWithArticles_Is409HasArticlesWithTheCount_AndNothingChanges()
    {
        using var client = Admin();
        var seed = await _articles.SeedMasterData(client);
        await _articles.CreateArticle(client, seed);
        var inactive = await _articles.CreateArticle(client, seed);
        var off = await client.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{inactive.Id}/active", inactive.ETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var history = await HistoryCount(seed.VendorId);

        var response = await Delete(client, seed.VendorId, seed.VendorETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasArticles", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await RowCount(seed.VendorId));
        Assert.Equal(history, await HistoryCount(seed.VendorId));
        Assert.True(await InList(client, seed.VendorId));
    }

    [Fact]
    public async Task Delete_VendorWhoseArticlesAreAllDeleted_Succeeds()
    {
        using var client = Admin();
        var seed = await _articles.SeedMasterData(client);
        var article = await _articles.CreateArticle(client, seed);
        Assert.Equal(HttpStatusCode.Conflict, (await Delete(client, seed.VendorId, seed.VendorETag)).StatusCode);

        var removed = await client.SendAsync(ArticleApi.Request(HttpMethod.Delete, $"{ArticleApi.Url}/{article.Id}", article.ETag));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        var response = await Delete(client, seed.VendorId, seed.VendorETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await RowCount(seed.VendorId));
    }

    // ---- Stock movements (data-model.md, contracts/ui-routes.md): a vendor in any delivery is refused with hasStockMovements ----

    [Fact]
    public async Task Delete_VendorInADelivery_Is409HasStockMovementsWithTheCount_AndNothingChanges()
    {
        using var client = Admin();
        var vendor = await CreateVendor(client);
        var location = await _stock.CreateLocation(client);
        await _stock.CreateDraft(client, StockApi.Delivery(vendor.Id, [location.Id]));
        var history = await HistoryCount(vendor.Id);

        var response = await Delete(client, vendor.Id, vendor.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasStockMovements", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await RowCount(vendor.Id));
        Assert.Equal(history, await HistoryCount(vendor.Id));
        Assert.True(await InList(client, vendor.Id));
    }
}
