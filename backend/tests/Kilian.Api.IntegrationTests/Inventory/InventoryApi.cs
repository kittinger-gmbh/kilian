using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Shared helpers of the inventory run tests: requests as JSON (<c>InventoryRunInput</c> of contracts/openapi.yaml), the refusal
/// members, and direct inserts of runs, movements and entries for states the API cannot reach yet (a booked run, counted entries).
/// Locations and articles come from <see cref="StockApi"/> and <see cref="ArticleApi"/>.
/// </summary>
internal sealed class InventoryApi(KilianFactory factory)
{
    public const string RunsUrl = "/api/inventory-runs";

    /// <summary>The Stichtag the factory's clock stands on in the shop's time zone (<see cref="KilianFactory.FixedNow"/> is 10:26 in Vienna).</summary>
    public static readonly DateOnly Today = new(2026, 3, 14);

    public static readonly DateOnly Yesterday = Today.AddDays(-1);

    public static readonly DateOnly Tomorrow = Today.AddDays(1);

    private static readonly ShopClock Shop = new(Options.Create(new ShopOptions()));

    public KilianFactory Factory => factory;

    public StockApi Stock { get; } = new(factory);

    public HttpClient Admin() => factory.CreateClientAs(Caller.Admin);

    public HttpClient As(Caller caller) => factory.CreateClientAs(caller);

    /// <summary>A created or read run: its id, its ETag and the body as JSON.</summary>
    public sealed record Run(Guid Id, string ETag, JsonElement Body);

    public static JsonObject Input(Guid locationId, string inventoryDate) => new()
    {
        ["locationId"] = locationId.ToString(),
        ["inventoryDate"] = inventoryDate,
    };

    public static JsonObject Input(Guid locationId, DateOnly inventoryDate) => Input(locationId, inventoryDate.ToString("yyyy-MM-dd"));

    public static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    /// <summary>The <c>code</c> member of a refusal, or <c>null</c>.</summary>
    public static string? Code(JsonElement problem) => problem.TryGetProperty("code", out var code) ? code.GetString() : null;

    public static DateTimeOffset CutoffOf(DateOnly date) => Shop.CutoffFor(date);

    public Task<HttpResponseMessage> List(HttpClient client) => client.GetAsync(RunsUrl);

    public Task<HttpResponseMessage> Get(HttpClient client, Guid id) => client.GetAsync($"{RunsUrl}/{id}");

    public Task<HttpResponseMessage> Create(HttpClient client, JsonObject body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, RunsUrl, body));

    public Task<HttpResponseMessage> Update(HttpClient client, Guid id, string? etag, JsonObject body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Put, $"{RunsUrl}/{id}", body, etag));

    public Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? etag) =>
        client.SendAsync(StockApi.Json(HttpMethod.Delete, $"{RunsUrl}/{id}", null, etag));

    public Task<HttpResponseMessage> Close(HttpClient client, Guid id, string? etag) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{RunsUrl}/{id}/close", null, etag));

    public Task<HttpResponseMessage> Reopen(HttpClient client, Guid id, string? etag) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{RunsUrl}/{id}/reopen", null, etag));

    public Task<HttpResponseMessage> History(HttpClient client, Guid id) => client.GetAsync($"{RunsUrl}/{id}/history");

    /// <summary>Creates a run as Admin and asserts 201; returns the run.</summary>
    public async Task<Run> CreateRun(Guid locationId, DateOnly inventoryDate, HttpClient? client = null)
    {
        var response = await Create(client ?? Admin(), Input(locationId, inventoryDate));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJson(response);
        return new Run(body.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, body);
    }

    /// <summary>Reads a run and returns its current ETag (the reads need no permission beyond the caller's own).</summary>
    public async Task<string> ETagOf(HttpClient client, Guid id)
    {
        var response = await Get(client, id);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    public static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    /// <summary>A run of a location that is booked (no API reaches that state yet): a finalized movement and the run that points to it.</summary>
    public async Task<Guid> SeedBookedRun(Guid locationId, DateOnly inventoryDate, Guid vendorId)
    {
        var movementId = Guid.CreateVersion7();
        var runId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using (var movement = connection.CreateCommand())
        {
            movement.CommandText = """
                INSERT INTO StockMovements (Id, Type, Status, ReasonId, VendorId, CreatedAt, CreatedById, CreatedByName,
                    LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName, EffectiveAt)
                VALUES (@id, 1, 2, @reason, @vendor, @at, 'seed', 'Seed', @at, 'seed', 'Seed', @at, 'Seed', @at)
                """;
            movement.Parameters.AddWithValue("@id", movementId);
            movement.Parameters.AddWithValue("@reason", Kilian.Api.MovementReasons.MovementReason.PurchaseId);
            movement.Parameters.AddWithValue("@vendor", vendorId);
            movement.Parameters.AddWithValue("@at", now);
            await movement.ExecuteNonQueryAsync();
        }

        await using var run = connection.CreateCommand();
        run.CommandText = """
            INSERT INTO InventoryRuns (Id, LocationId, InventoryDate, CutoffAt, Status, MovementId, CreatedAt, CreatedById, CreatedByName,
                LastChangedAt, LastChangedById, LastChangedByName, BookedAt, BookedByName)
            VALUES (@id, @location, @date, @cutoff, 3, @movement, @at, 'seed', 'Seed', @at, 'seed', 'Seed', @at, 'Seed')
            """;
        run.Parameters.AddWithValue("@id", runId);
        run.Parameters.AddWithValue("@location", locationId);
        run.Parameters.AddWithValue("@date", inventoryDate.ToDateTime(TimeOnly.MinValue));
        run.Parameters.AddWithValue("@cutoff", CutoffOf(inventoryDate));
        run.Parameters.AddWithValue("@movement", movementId);
        run.Parameters.AddWithValue("@at", now);
        await run.ExecuteNonQueryAsync();
        return runId;
    }

    /// <summary>Adds a counted entry straight into the table (the entry endpoints come with US2).</summary>
    public async Task SeedEntry(Guid runId, Guid articleId, decimal quantity, decimal valuation, bool adjusted = false)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO InventoryEntries (Id, RunId, ArticleId, Quantity, Valuation, IsValuationAdjusted,
                CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName)
            VALUES (@id, @run, @article, @quantity, @valuation, @adjusted, @at, 'seed', 'Seed', @at, 'seed', 'Seed')
            """;
        command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@run", runId);
        command.Parameters.AddWithValue("@article", articleId);
        command.Parameters.AddWithValue("@quantity", quantity);
        command.Parameters.AddWithValue("@valuation", valuation);
        command.Parameters.AddWithValue("@adjusted", adjusted);
        command.Parameters.AddWithValue("@at", DateTimeOffset.UtcNow);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>One scan of the auto mode: <c>POST …/scans {entryId, ean}</c>.</summary>
    public Task<HttpResponseMessage> Scan(HttpClient client, Guid runId, Guid entryId, string ean) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{RunsUrl}/{runId}/scans", new JsonObject
        {
            ["entryId"] = entryId.ToString(),
            ["ean"] = ean,
        }));

    /// <summary>One page of the entries of a run (page 1 when <paramref name="page"/> is <c>null</c>).</summary>
    public Task<HttpResponseMessage> ListEntries(HttpClient client, Guid runId, int? page = null) =>
        client.GetAsync(page is { } number ? $"{RunsUrl}/{runId}/entries?page={number}" : $"{RunsUrl}/{runId}/entries");

    /// <summary>Sets the stored "Bewertung" of an article directly (the article endpoints take it with US3).</summary>
    public async Task SetArticleValuation(Guid articleId, decimal? valuation)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Articles SET Valuation = @valuation WHERE Id = @article";
        command.Parameters.AddWithValue("@valuation", (object?)valuation ?? DBNull.Value);
        command.Parameters.AddWithValue("@article", articleId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    /// <summary>Removes every entry of a run (directly, until the entry endpoints exist); returns the number removed.</summary>
    public async Task<int> DeleteEntries(Guid runId)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM InventoryEntries WHERE RunId = @run";
        command.Parameters.AddWithValue("@run", runId);
        return await command.ExecuteNonQueryAsync();
    }

    public Task<int> EntryCount(Guid runId) =>
        Stock.Scalar<int>("SELECT COUNT(*) FROM InventoryEntries WHERE RunId = @run", ("@run", runId));

    /// <summary>The stored status of a run: 1 open, 2 closed, 3 booked.</summary>
    public Task<byte> StatusOf(Guid runId) =>
        Stock.Scalar<byte>("SELECT Status FROM InventoryRuns WHERE Id = @run", ("@run", runId));

    public async Task<bool> Exists(Guid runId) =>
        await Stock.Scalar<int>("SELECT COUNT(*) FROM InventoryRuns WHERE Id = @run", ("@run", runId)) == 1;

    /// <summary>Runs one statement with named parameters, for seeds and checks the API cannot express.</summary>
    public async Task Execute(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// A finalized movement with a ledger row of <paramref name="delta"/> at the location, effective at <paramref name="effectiveAt"/>
    /// (back-dated, or after a cutoff). Negative deltas are allowed here; the API refuses stock below 0 for manual movements.
    /// </summary>
    public async Task SeedLedger(Guid locationId, Guid articleId, Guid vendorId, decimal delta, DateTimeOffset effectiveAt)
    {
        var movementId = Guid.CreateVersion7();
        var now = factory.Time.GetUtcNow();
        await Execute("""
            INSERT INTO StockMovements (Id, Type, Status, ReasonId, VendorId, CreatedAt, CreatedById, CreatedByName,
                LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName, EffectiveAt)
            VALUES (@id, 1, 2, @reason, @vendor, @now, 'seed', 'Seed', @now, 'seed', 'Seed', @now, 'Seed', @effective)
            """,
            ("@id", movementId),
            ("@reason", Kilian.Api.MovementReasons.MovementReason.PurchaseId),
            ("@vendor", vendorId),
            ("@now", now),
            ("@effective", effectiveAt));
        await Execute(
            "INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta, EffectiveAt) VALUES (@movement, @article, @location, @delta, @effective)",
            ("@movement", movementId),
            ("@article", articleId),
            ("@location", locationId),
            ("@delta", delta),
            ("@effective", effectiveAt));
    }
}
