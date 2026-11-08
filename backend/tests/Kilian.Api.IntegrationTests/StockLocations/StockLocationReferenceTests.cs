using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Inventory;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.StockLocations;

/// <summary>
/// Rules that look at stock and movements (FR-005, FR-006, FR-008; data-model.md; research R5): deactivating a location
/// with stock is refused (<c>hasStock</c>), deleting a location or reason that a movement refers to is refused (<c>inUse</c>),
/// and deleting a location that an inventory run refers to, in any status, is refused (<c>hasInventoryRuns</c>).
/// The finalize endpoint comes in US2, so ledger rows and movements are inserted directly.
/// </summary>
public sealed class StockLocationReferenceTests : IClassFixture<KilianFactory>
{
    private const string LocationsUrl = "/api/stock-locations";
    private const string ReasonsUrl = "/api/movement-reasons";
    private static readonly Guid PurchaseReasonId = Guid.Parse("00000000-0000-7000-8000-000000000001");
    private static readonly Guid TransferReasonId = Guid.Parse("00000000-0000-7000-8000-000000000003");

    private readonly KilianFactory _factory;
    private readonly ArticleApi _articles;
    private readonly InventoryApi _inventory;

    public StockLocationReferenceTests(KilianFactory factory)
    {
        _factory = factory;
        _articles = new ArticleApi(factory);
        _inventory = new InventoryApi(factory);
    }

    private sealed record Item(Guid Id, string Name, string ETag);

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch)
    {
        var request = new HttpRequestMessage(method, url);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private async Task<Item> CreateLocation(HttpClient client)
    {
        var name = $"Lagerort {Guid.NewGuid():N}";
        var response = await client.PostAsJsonAsync(LocationsUrl, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Item(json.GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    private async Task<Item> CreateReason(HttpClient client)
    {
        var name = $"Grund {Guid.NewGuid():N}";
        var response = await client.PostAsJsonAsync(ReasonsUrl, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return new Item(json.GetProperty("id").GetGuid(), name, response.Headers.ETag!.Tag);
    }

    private async Task<SqlConnection> OpenConnection()
    {
        var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private async Task Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = await OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Inserts a movement row; <paramref name="finalized"/> sets the status and the finalized stamp.</summary>
    private async Task<Guid> InsertMovement(int type, bool finalized, Guid reasonId, Guid? sourceLocationId = null, Guid? destinationLocationId = null)
    {
        var id = Guid.CreateVersion7();
        await Execute(
            """
            INSERT INTO StockMovements (Id, Type, Status, ReasonId, SourceLocationId, DestinationLocationId, CreatedAt, CreatedById, CreatedByName,
                LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName, EffectiveAt)
            VALUES (@id, @type, @status, @reason, @source, @destination, @now, 'test', 'Test', @now, 'test', 'Test', @finalizedAt, @finalizedBy, @finalizedAt)
            """,
            ("@id", id),
            ("@type", type),
            ("@status", finalized ? 2 : 1),
            ("@reason", reasonId),
            ("@source", sourceLocationId),
            ("@destination", destinationLocationId),
            ("@now", DateTimeOffset.UtcNow),
            ("@finalizedAt", finalized ? DateTimeOffset.UtcNow : null),
            ("@finalizedBy", finalized ? "Test" : null));
        return id;
    }

    private Task Ledger(Guid movementId, Guid articleId, Guid locationId, decimal delta) =>
        Execute(
            "INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta) VALUES (@movement, @article, @location, @delta)",
            ("@movement", movementId),
            ("@article", articleId),
            ("@location", locationId),
            ("@delta", delta));

    private async Task<Guid> CreateArticle(HttpClient admin, ArticleApi.Seed seed)
    {
        var (id, _) = await _articles.CreateArticle(admin, seed);
        return id;
    }

    private async Task<(bool IsActive, string Name)> LocationRow(Guid id)
    {
        await using var connection = await OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IsActive, Name FROM StockLocations WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetBoolean(0), reader.GetString(1));
    }

    private async Task<long> LocationCount(Guid id)
    {
        await using var connection = await OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT_BIG(*) FROM StockLocations WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Deactivate_WhileAnArticleHasStockThere_Returns409HasStockWithTheCountOfArticles()
    {
        using var admin = Admin();
        var seed = await _articles.SeedMasterData(admin);
        var location = await CreateLocation(admin);
        var other = await CreateLocation(admin);
        var first = await CreateArticle(admin, seed);
        var second = await CreateArticle(admin, seed);
        var balanced = await CreateArticle(admin, seed);
        var movement = await InsertMovement(1, finalized: true, PurchaseReasonId);
        await Ledger(movement, first, location.Id, 5m);
        await Ledger(movement, second, location.Id, 0.5m);
        await Ledger(movement, balanced, location.Id, 2m);
        await Ledger(movement, balanced, location.Id, -2m);
        await Ledger(movement, first, other.Id, 9m);

        var response = await admin.SendAsync(Request(HttpMethod.Put, $"{LocationsUrl}/{location.Id}/active", location.ETag)
            .WithJson("{\"isActive\":false}"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasStock", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.True((await LocationRow(location.Id)).IsActive);
    }

    [Fact]
    public async Task Deactivate_WhenEveryArticleSumsToZeroThere_Succeeds()
    {
        using var admin = Admin();
        var seed = await _articles.SeedMasterData(admin);
        var location = await CreateLocation(admin);
        var article = await CreateArticle(admin, seed);
        var movement = await InsertMovement(1, finalized: true, PurchaseReasonId);
        await Ledger(movement, article, location.Id, 3m);
        await Ledger(movement, article, location.Id, -3m);

        var response = await admin.SendAsync(Request(HttpMethod.Put, $"{LocationsUrl}/{location.Id}/active", location.ETag)
            .WithJson("{\"isActive\":false}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await LocationRow(location.Id)).IsActive);
    }

    [Fact]
    public async Task Delete_LocationReferencedByDraftTransferAndDeliveryLocation_Returns409InUseWithTheCountOfMovements()
    {
        using var admin = Admin();
        var location = await CreateLocation(admin);
        await InsertMovement(2, finalized: false, TransferReasonId, sourceLocationId: location.Id);
        var delivery = await InsertMovement(1, finalized: false, PurchaseReasonId);
        await Execute(
            "INSERT INTO StockMovementLocations (MovementId, LocationId, Position) VALUES (@movement, @location, 0)",
            ("@movement", delivery),
            ("@location", location.Id));

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await LocationCount(location.Id));
    }

    [Fact]
    public async Task Delete_LocationOnlyReferencedByAFinalizedLedgerRow_Returns409InUse()
    {
        using var admin = Admin();
        var seed = await _articles.SeedMasterData(admin);
        var location = await CreateLocation(admin);
        var article = await CreateArticle(admin, seed);
        var movement = await InsertMovement(1, finalized: true, PurchaseReasonId);
        await Ledger(movement, article, location.Id, 1m);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("inUse", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_LocationReferencedOnlyByALine_Returns409InUse()
    {
        using var admin = Admin();
        var location = await CreateLocation(admin);
        var correction = await InsertMovement(3, finalized: false, PurchaseReasonId);
        await Execute(
            """
            INSERT INTO StockMovementLines (Id, MovementId, Position, ArticleId, ArticleName, LocationId)
            VALUES (@id, @movement, 0, NULL, 'Ohne Artikel', @location)
            """,
            ("@id", Guid.CreateVersion7()),
            ("@movement", correction),
            ("@location", location.Id));

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Delete_LocationWithInventoryRuns_Returns409HasInventoryRunsWithTheCountOfRuns_AndNothingIsDeleted()
    {
        using var admin = Admin();
        var seed = await _inventory.Stock.Articles.SeedMasterData(admin);
        var location = await CreateLocation(admin);
        await _inventory.SeedBookedRun(location.Id, new DateOnly(2026, 3, 10), seed.VendorId);
        await _inventory.CreateRun(location.Id, InventoryApi.Today, admin);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasInventoryRuns", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await LocationCount(location.Id));
        Assert.Equal(2, await _inventory.Stock.Scalar<int>("SELECT COUNT(*) FROM InventoryRuns WHERE LocationId = @id", ("@id", location.Id)));
    }

    [Fact]
    public async Task Delete_LocationWithOneOpenInventoryRun_Returns409HasInventoryRunsWithCountOne()
    {
        using var admin = Admin();
        var location = await CreateLocation(admin);
        await _inventory.CreateRun(location.Id, InventoryApi.Today, admin);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasInventoryRuns", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await LocationCount(location.Id));
    }

    [Fact]
    public async Task Delete_LocationWithMovementAndInventoryRun_Returns409InUseFirst()
    {
        using var admin = Admin();
        var location = await CreateLocation(admin);
        await InsertMovement(2, finalized: false, TransferReasonId, sourceLocationId: location.Id);
        await _inventory.CreateRun(location.Id, InventoryApi.Today, admin);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("inUse", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(1, await LocationCount(location.Id));
    }

    [Fact]
    public async Task Delete_UnusedLocation_StillSucceeds()
    {
        using var admin = Admin();
        var location = await CreateLocation(admin);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{LocationsUrl}/{location.Id}", location.ETag));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Delete_AdminReferencedByAMovement_Returns409InUse()
    {
        using var admin = Admin();
        var reason = await CreateReason(admin);
        await InsertMovement(3, finalized: false, reason.Id);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{ReasonsUrl}/{reason.Id}", reason.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Delete_ReasonWithoutMovements_StillSucceeds()
    {
        using var admin = Admin();
        var reason = await CreateReason(admin);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{ReasonsUrl}/{reason.Id}", reason.ETag));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}

internal static class HttpRequestMessageExtensions
{
    public static HttpRequestMessage WithJson(this HttpRequestMessage request, string json)
    {
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        return request;
    }
}
