using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Articles;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Shared helpers of the stock movement tests: locations, articles with EANs through <see cref="ArticleApi"/>, movement documents as
/// JSON (<c>StockMovementDocument</c> of contracts/openapi.yaml), requests, and direct reads of the movement tables.
/// </summary>
internal sealed class StockApi(KilianFactory factory)
{
    public const string MovementsUrl = "/api/stock-movements";
    public const string LocationsUrl = "/api/stock-locations";
    public const string LookupUrl = "/api/articles/lookup";
    public const string ArticlesUrl = "/api/articles";
    public const string VendorsUrl = "/api/vendors";

    /// <summary>The Entra <c>oid</c> of the default token of <see cref="Caller.User"/> and <see cref="Caller.Admin"/>.</summary>
    public const string UserOid = "11111111-1111-1111-1111-111111111111";

    private static int _counter;

    private readonly ArticleApi _articles = new(factory);

    public KilianFactory Factory => factory;

    public ArticleApi Articles => _articles;

    public HttpClient Admin() => factory.CreateClientAs(Caller.Admin);

    public HttpClient As(Caller caller) => factory.CreateClientAs(caller);

    /// <summary>Another person with the User role: a different Entra <c>oid</c>, so the history attributes the change to them.</summary>
    public HttpClient OtherUser(string oid)
    {
        var client = factory.CreateClient();
        var token = factory.Jwt.Mint(new TokenOptions
        {
            Oid = oid,
            Name = "Max Mustermann",
            PreferredUsername = "max.mustermann@example.com",
            Roles = ["User"],
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static string UniqueName(string prefix) => $"{prefix} {Interlocked.Increment(ref _counter)} {Guid.NewGuid():N}";

    /// <summary>A valid EAN-13 with the GS1 check digit for a 12-digit body (no leading 0 needed).</summary>
    public static string Ean13(string body12) => body12 + CheckDigit(body12);

    /// <summary>A valid EAN-8 with the GS1 check digit for a 7-digit body.</summary>
    public static string Ean8(string body7) => body7 + CheckDigit(body7);

    /// <summary>The GS1 modulo-10 check digit: weights 3 and 1 counted from the right.</summary>
    public static int CheckDigit(string body)
    {
        var sum = 0;
        for (var i = 0; i < body.Length; i++)
        {
            var digit = body[body.Length - 1 - i] - '0';
            sum += i % 2 == 0 ? digit * 3 : digit;
        }

        return (10 - sum % 10) % 10;
    }

    /// <summary>An active location, created as Admin; returns its id and ETag.</summary>
    public async Task<(Guid Id, string ETag)> CreateLocation(HttpClient admin, string? name = null)
    {
        var response = await admin.PostAsJsonAsync(LocationsUrl, new { name = name ?? UniqueName("Lager") });
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return ((await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    /// <summary>Deactivates a location with no stock (allowed); returns the response.</summary>
    public Task<HttpResponseMessage> DeactivateLocation(HttpClient admin, Guid id, string etag) =>
        admin.SendAsync(Json(HttpMethod.Put, $"{LocationsUrl}/{id}/active", new JsonObject { ["isActive"] = false }, etag));

    /// <summary>Deactivates or reactivates a vendor as Admin.</summary>
    public Task<HttpResponseMessage> SetVendorActive(HttpClient admin, Guid id, string etag, bool isActive) =>
        admin.SendAsync(Json(HttpMethod.Put, $"{VendorsUrl}/{id}/active", new JsonObject { ["isActive"] = isActive }, etag));

    /// <summary>An article of the seed's vendor carrying the given EANs (normalised or not); returns its id, ETag and name.</summary>
    public async Task<(Guid Id, string ETag, string Name)> CreateArticle(HttpClient admin, ArticleApi.Seed seed, string? name = null, params string[] eans)
    {
        var article = name ?? ArticleApi.UniqueName("Stumpenkerze");
        var overrides = new JsonObject { ["eans"] = new JsonArray(eans.Select(e => (JsonNode)JsonValue.Create(e)!).ToArray()) };
        var response = await admin.PostAsJsonAsync(ArticlesUrl, ArticleApi.Body(seed, article, overrides));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var body = await ArticleApi.ReadJson(response);
        return (body.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, article);
    }

    /// <summary>An article of the seed's vendor with a manufacturer number (or none); returns its id.</summary>
    public async Task<Guid> CreateArticleWithManufacturerNumber(HttpClient admin, ArticleApi.Seed seed, string name, string? manufacturerNumber)
    {
        var overrides = new JsonObject { ["manufacturerNumber"] = manufacturerNumber };
        var response = await admin.PostAsJsonAsync(ArticlesUrl, ArticleApi.Body(seed, name, overrides));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid();
    }

    /// <summary>A document line: the client-made line id, the article and the counts per location (decimal text, so "2.5" stays exact).</summary>
    public static JsonObject Line(Guid id, Guid articleId, params (Guid Location, string Quantity)[] counts)
    {
        var line = new JsonObject { ["id"] = id.ToString(), ["articleId"] = articleId.ToString() };
        if (counts.Length > 0)
        {
            line["counts"] = new JsonArray(counts.Select(c => (JsonNode)new JsonObject
            {
                ["locationId"] = c.Location.ToString(),
                ["quantity"] = JsonNode.Parse(c.Quantity),
            }).ToArray());
        }

        return line;
    }

    /// <summary>
    /// A complete delivery document: vendor, locations and lines (the whole draft, as the editor sends it). <c>type</c> is required to
    /// start a draft (<c>StockMovementCreate</c>) and ignored when saving one.
    /// </summary>
    public static JsonObject Delivery(Guid? vendorId, IEnumerable<Guid> locations, params JsonObject[] lines) => new()
    {
        ["type"] = "delivery",
        ["vendorId"] = vendorId?.ToString(),
        ["locationIds"] = new JsonArray(locations.Select(l => (JsonNode)JsonValue.Create(l.ToString())!).ToArray()),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    public static HttpRequestMessage Json(HttpMethod method, string url, JsonNode? body = null, string? ifMatch = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    /// <summary>A draft as the API returned it: the body and the ETag for the next <c>If-Match</c>.</summary>
    public sealed record Stored(Guid Id, string ETag, JsonElement Body);

    /// <summary>Starts a draft with <c>POST</c> and asserts 201.</summary>
    public async Task<Stored> CreateDraft(HttpClient client, JsonObject body)
    {
        var response = await client.SendAsync(Json(HttpMethod.Post, MovementsUrl, body));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        return new Stored(json.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, json);
    }

    public Task<HttpResponseMessage> Create(HttpClient client, JsonObject body) =>
        client.SendAsync(Json(HttpMethod.Post, MovementsUrl, body));

    public Task<HttpResponseMessage> Save(HttpClient client, Guid id, string etag, JsonObject document) =>
        client.SendAsync(Json(HttpMethod.Put, $"{MovementsUrl}/{id}", document, etag));

    public Task<HttpResponseMessage> Get(HttpClient client, Guid id) =>
        client.GetAsync($"{MovementsUrl}/{id}");

    public Task<HttpResponseMessage> Finalize(HttpClient client, Guid id, string etag) =>
        client.SendAsync(Json(HttpMethod.Post, $"{MovementsUrl}/{id}/finalize", null, etag));

    public Task<HttpResponseMessage> Discard(HttpClient client, Guid id, string etag) =>
        client.SendAsync(Json(HttpMethod.Delete, $"{MovementsUrl}/{id}", null, etag));

    public async Task<JsonElement> History(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{MovementsUrl}/{id}/history");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    public static string[] Events(JsonElement history) =>
        history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray();

    /// <summary>The <c>changes</c> of one history entry as <c>{field, old, new}</c> elements.</summary>
    public static JsonElement[] Changes(JsonElement entry) =>
        entry.GetProperty("changes").EnumerateArray().Select(c => c.Clone()).ToArray();

    public async Task<T> Scalar<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The ledger rows of one movement: article, location and delta.</summary>
    public async Task<List<(Guid ArticleId, Guid LocationId, decimal Delta)>> Entries(Guid movementId)
    {
        var rows = new List<(Guid, Guid, decimal)>();
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ArticleId, LocationId, Delta FROM StockEntries WHERE MovementId = @movement ORDER BY ArticleId, LocationId";
        command.Parameters.AddWithValue("@movement", movementId);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetDecimal(2)));
        }

        return rows;
    }

    /// <summary>
    /// The ledger invariant (research R6): no (article, location) pair may sum below zero. Call it at the end of tests that finalize
    /// movements; it checks the whole ledger, so it also catches damage done by a race.
    /// </summary>
    public async Task AssertNoNegativeStock()
    {
        var negative = new List<string>();
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ArticleId, LocationId, SUM(Delta) FROM StockEntries GROUP BY ArticleId, LocationId HAVING SUM(Delta) < 0";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            negative.Add($"article {reader.GetGuid(0)} at {reader.GetGuid(1)}: {reader.GetDecimal(2)}");
        }

        Assert.True(negative.Count == 0, "Negative stock in the ledger: " + string.Join("; ", negative));
    }

    public Task<int> LineCount(Guid movementId) =>
        Scalar<int>("SELECT COUNT(*) FROM StockMovementLines WHERE MovementId = @movement", ("@movement", movementId));

    /// <summary>The stored status of a movement as its API name (<c>draft</c> or <c>finalized</c>).</summary>
    public async Task<string> StatusOf(Guid movementId) =>
        await Scalar<byte>("SELECT Status FROM StockMovements WHERE Id = @movement", ("@movement", movementId)) == 2 ? "finalized" : "draft";

    /// <summary>
    /// A finalized delivery of one article into one location, written straight into the tables (no API), for tests that need stock
    /// before the delivery flow exists. Returns the movement id.
    /// </summary>
    public async Task<Guid> InsertFinalizedDelivery(Guid vendorId, Guid articleId, Guid locationId, decimal quantity)
    {
        var movementId = Guid.CreateVersion7();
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
            movement.Parameters.AddWithValue("@reason", MovementReason.PurchaseId);
            movement.Parameters.AddWithValue("@vendor", vendorId);
            movement.Parameters.AddWithValue("@at", now);
            await movement.ExecuteNonQueryAsync();
        }

        await using var entry = connection.CreateCommand();
        entry.CommandText = "INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta) VALUES (@movement, @article, @location, @delta)";
        entry.Parameters.AddWithValue("@movement", movementId);
        entry.Parameters.AddWithValue("@article", articleId);
        entry.Parameters.AddWithValue("@location", locationId);
        entry.Parameters.AddWithValue("@delta", quantity);
        await entry.ExecuteNonQueryAsync();
        return movementId;
    }
}
