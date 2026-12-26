using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Categories;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>Shared helpers of the article tests: seeding a vendor, a parent with a leaf subcategory and an account through the API, and creating articles.</summary>
internal sealed class ArticleApi(KilianFactory factory)
{
    public const string Url = "/api/articles";
    public const byte ArticleType = 4; // HistoryEntityType.Article

    private static int _name;
    private static int _ean;
    private static int _clearing;

    /// <summary>
    /// A new valid EAN-13 in the test range <c>45…</c> with its GS1 check digit. An EAN is the primary key of <c>ArticleEans</c>, so it is unique
    /// across all articles of the database: every test takes its own.
    /// </summary>
    public static string NewEan()
    {
        var body = "45" + Interlocked.Increment(ref _ean).ToString("D10");
        var sum = 0;
        for (var i = 0; i < body.Length; i++)
        {
            sum += (body[i] - '0') * (i % 2 == 0 ? 1 : 3);
        }

        return body + ((10 - sum % 10) % 10).ToString();
    }

    /// <summary>A vendor, a leaf category beneath a parent, and an account, all active.</summary>
    public sealed record Seed(Guid VendorId, string VendorETag, Guid AccountId, Guid ParentId, Guid CategoryId, string CategoryETag);

    public KilianFactory Factory => factory;

    public HttpClient Admin() => factory.CreateClientAs(Caller.Admin);

    public static string UniqueName(string prefix = "Artikel") => $"{prefix} {Interlocked.Increment(ref _name)} {Guid.NewGuid():N}";

    public static StringContent Json(string json, string mediaType = "application/json") => new(json, Encoding.UTF8, mediaType);

    public static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    public static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    /// <summary>The request body of <c>POST /api/articles</c> with valid defaults; <paramref name="overrides"/> replaces single properties.</summary>
    public static JsonObject Body(Seed seed, string? name = null, JsonObject? overrides = null)
    {
        var body = new JsonObject
        {
            ["name"] = name ?? UniqueName(),
            ["vendorId"] = seed.VendorId.ToString(),
            ["categoryId"] = seed.CategoryId.ToString(),
            ["buyingPrice"] = 3.98m,
            ["sellingPrice"] = 10m,
            ["eans"] = new JsonArray(),
        };
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                body[key] = value?.DeepClone();
            }
        }

        return body;
    }

    public static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch = null, string? json = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = json is null ? null : Json(json) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    /// <summary>Seeds an active vendor, an account and a parent category with one leaf subcategory, through the API as Admin.</summary>
    public async Task<Seed> SeedMasterData(HttpClient admin)
    {
        var vendor = await admin.PostAsJsonAsync("/api/vendors", new { name = UniqueName("Dekowelt"), calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, vendor.StatusCode);
        var vendorId = (await ReadJson(vendor)).GetProperty("id").GetGuid();

        var categories = new CategoryApi(factory);
        var account = await categories.CreateAccount(admin);
        var parent = await categories.CreateCategory(admin, account.Id);
        var leaf = await categories.CreateCategory(admin, account.Id, parent.Id);

        return new Seed(vendorId, vendor.Headers.ETag!.Tag, account.Id, parent.Id, leaf.Id, leaf.ETag);
    }

    /// <summary>
    /// Seeds master data for commission articles (feature 017): a vendor through the API, a Verrechnungskonto and a commission subcategory
    /// directly in the database. <see cref="Seed.ParentId"/> is the built-in category.
    /// </summary>
    public async Task<Seed> SeedCommissionMasterData(HttpClient admin)
    {
        var vendor = await admin.PostAsJsonAsync("/api/vendors", new { name = UniqueName("Kommittent"), calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, vendor.StatusCode);
        var vendorId = (await ReadJson(vendor)).GetProperty("id").GetGuid();

        // Above the numbers single tests take for themselves; a number is unique in the database, so every call takes its own.
        var accountId = await PosTestData.SeedClearingAccountAsync(factory, (short)(3500 + Interlocked.Increment(ref _clearing) % 500));
        var categoryId = await PosTestData.SeedCommissionCategoryAsync(factory, accountId);
        var category = await admin.GetAsync($"/api/categories/{categoryId}");
        Assert.Equal(HttpStatusCode.OK, category.StatusCode);

        return new Seed(vendorId, vendor.Headers.ETag!.Tag, accountId, Category.CommissionId, categoryId, category.Headers.ETag!.Tag);
    }

    /// <summary><see cref="Body"/> for a commission article: without prices unless given.</summary>
    public static JsonObject CommissionBody(Seed seed, string? name = null, decimal? buyingPrice = null, decimal? sellingPrice = null) =>
        Body(seed, name, new JsonObject { ["buyingPrice"] = buyingPrice, ["sellingPrice"] = sellingPrice });

    /// <summary>Creates an article as Admin through the API and returns its id and ETag.</summary>
    public async Task<(Guid Id, string ETag)> CreateArticle(HttpClient admin, Seed seed, string? name = null)
    {
        var response = await admin.PostAsJsonAsync(Url, Body(seed, name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    public async Task<JsonElement> History(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    public static string[] Events(JsonElement history) =>
        history.EnumerateArray().Select(e => e.GetProperty("event").GetString()!).ToArray();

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

    public Task<int> ArticleCount(Guid vendorId) =>
        Scalar<int>("SELECT COUNT(*) FROM Articles WHERE VendorId = @vendor", ("@vendor", vendorId));

    /// <summary>History entries of the articles of one vendor; zero after a refused request.</summary>
    public Task<int> HistoryCountOfVendor(Guid vendorId) =>
        Scalar<int>(
            $"SELECT COUNT(*) FROM HistoryEntries h JOIN Articles a ON a.Id = h.EntityId WHERE h.EntityType = {ArticleType} AND a.VendorId = @vendor",
            ("@vendor", vendorId));
}
