using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Commission articles (feature 017, US4, FR-016, research R7) are refused in deliveries, transfers and corrections: a create or a save with
/// such a line answers 409 <c>commissionArticle</c> with the line ids and stores nothing, and a finalize refuses such a line too. The
/// finalize case moves a saved line to a commission article in the table, because no API path can do that (the category border holds).
/// </summary>
public sealed class CommissionStockTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public CommissionStockTests(KilianFactory factory) => _api = new StockApi(factory);

    /// <summary>The vendor of the document, two locations and a reason for corrections.</summary>
    private sealed record Places(Guid Vendor, Guid Shelf, Guid Cellar, Guid Reason);

    private async Task<Places> NewPlaces(HttpClient admin, Guid vendor)
    {
        var (shelf, _) = await _api.CreateLocation(admin);
        var (cellar, _) = await _api.CreateLocation(admin);
        var reason = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = ArticleApi.UniqueName("Bruch") });
        Assert.Equal(HttpStatusCode.Created, reason.StatusCode);
        return new Places(vendor, shelf, cellar, (await ArticleApi.ReadJson(reason)).GetProperty("id").GetGuid());
    }

    /// <summary>A commission article of the seed's vendor (consignor), without a stored price.</summary>
    private static async Task<Guid> CommissionArticle(HttpClient admin, ArticleApi.Seed seed)
    {
        var response = await admin.PostAsJsonAsync(ArticleApi.Url, ArticleApi.CommissionBody(seed, null, null, 3.50m));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid();
    }

    /// <summary>The document without lines, as a draft is created or saved with its header: type, vendor or locations, reason.</summary>
    private static JsonObject Header(string kind, Places places)
    {
        var header = kind switch
        {
            "delivery" => Delivery(places.Vendor, [places.Shelf, places.Cellar]),
            "transfer" => new JsonObject
            {
                ["type"] = "transfer",
                ["sourceLocationId"] = places.Shelf.ToString(),
                ["destinationLocationId"] = places.Cellar.ToString(),
            },
            "correction" => new JsonObject { ["type"] = "correction", ["reasonId"] = places.Reason.ToString() },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind),
        };
        header["lines"] = new JsonArray();
        return header;
    }

    /// <summary>One line of the document of <paramref name="kind"/>: one piece at the shelf (a correction adds one).</summary>
    private static JsonObject DocumentLine(string kind, Places places, Guid article, Guid lineId) => kind switch
    {
        "delivery" => Line(lineId, article, (places.Shelf, "1")),
        "transfer" => new JsonObject { ["id"] = lineId.ToString(), ["articleId"] = article.ToString(), ["quantity"] = JsonNode.Parse("1") },
        "correction" => new JsonObject
        {
            ["id"] = lineId.ToString(),
            ["articleId"] = article.ToString(),
            ["locationId"] = places.Shelf.ToString(),
            ["quantity"] = JsonNode.Parse("1"),
            ["enteredAs"] = "change",
        },
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind),
    };

    private static JsonObject With(JsonObject header, params JsonObject[] lines)
    {
        header["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray());
        return header;
    }

    private static async Task<JsonElement> Refusal(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private static Guid[] LineIds(JsonElement problem) =>
        problem.GetProperty("lineIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();

    private async Task Execute(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_api.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    [Theory]
    [InlineData("delivery")]
    [InlineData("transfer")]
    [InlineData("correction")]
    public async Task Create_RefusesCommissionArticle_AndStoresNothing(string kind)
    {
        using var admin = _api.Admin();
        var commissionSeed = await _api.Articles.SeedCommissionMasterData(admin);
        var article = await CommissionArticle(admin, commissionSeed);
        var places = await NewPlaces(admin, commissionSeed.VendorId);
        var lineId = Guid.CreateVersion7();

        var refused = await Refusal(await _api.Create(admin, With(Header(kind, places), DocumentLine(kind, places, article, lineId))), HttpStatusCode.Conflict);

        Assert.Equal("commissionArticle", refused.GetProperty("code").GetString());
        Assert.Equal([lineId], LineIds(refused));
    }

    [Theory]
    [InlineData("delivery")]
    [InlineData("transfer")]
    [InlineData("correction")]
    public async Task Save_RefusesCommissionArticle_AndKeepsTheDraftEmpty(string kind)
    {
        using var admin = _api.Admin();
        var commissionSeed = await _api.Articles.SeedCommissionMasterData(admin);
        var article = await CommissionArticle(admin, commissionSeed);
        var places = await NewPlaces(admin, commissionSeed.VendorId);
        var draft = await _api.CreateDraft(admin, Header(kind, places));
        var lineId = Guid.CreateVersion7();

        var refused = await Refusal(
            await _api.Save(admin, draft.Id, draft.ETag, With(Header(kind, places), DocumentLine(kind, places, article, lineId))),
            HttpStatusCode.Conflict);

        Assert.Equal("commissionArticle", refused.GetProperty("code").GetString());
        Assert.Equal([lineId], LineIds(refused));
        Assert.Equal(0, await _api.LineCount(draft.Id));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
    }

    [Fact]
    public async Task Save_ReportsOnlyTheCommissionLines_InAMixedDelivery()
    {
        using var admin = _api.Admin();
        var normalSeed = await _api.Articles.SeedMasterData(admin);
        var (normal, _, _) = await _api.CreateArticle(admin, normalSeed);
        var commissionSeed = await _api.Articles.SeedCommissionMasterData(admin);
        var commission = await CommissionArticle(admin, commissionSeed);
        var places = await NewPlaces(admin, normalSeed.VendorId);
        var draft = await _api.CreateDraft(admin, Header("delivery", places));
        var normalLine = Guid.CreateVersion7();
        var commissionLine = Guid.CreateVersion7();

        var refused = await Refusal(
            await _api.Save(admin, draft.Id, draft.ETag, With(
                Header("delivery", places),
                Line(normalLine, normal, (places.Shelf, "2")),
                Line(commissionLine, commission, (places.Shelf, "1")))),
            HttpStatusCode.Conflict);

        Assert.Equal("commissionArticle", refused.GetProperty("code").GetString());
        Assert.Equal([commissionLine], LineIds(refused));
        Assert.Equal(0, await _api.LineCount(draft.Id));
    }

    [Theory]
    [InlineData("delivery")]
    [InlineData("transfer")]
    [InlineData("correction")]
    public async Task Finalize_RefusesCommissionArticle_EvenWhenTheLineWasSavedBefore(string kind)
    {
        using var admin = _api.Admin();
        var normalSeed = await _api.Articles.SeedMasterData(admin);
        var (normal, _, _) = await _api.CreateArticle(admin, normalSeed);
        var commissionSeed = await _api.Articles.SeedCommissionMasterData(admin);
        var commission = await CommissionArticle(admin, commissionSeed);
        var places = await NewPlaces(admin, normalSeed.VendorId);
        var draft = await _api.CreateDraft(admin, Header(kind, places));
        var lineId = Guid.CreateVersion7();
        var saved = await _api.Save(admin, draft.Id, draft.ETag, With(Header(kind, places), DocumentLine(kind, places, normal, lineId)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // A stored line that now names a commission article: the database state a finalize must refuse.
        await Execute("UPDATE StockMovementLines SET ArticleId = @article WHERE Id = @line", ("@article", commission), ("@line", lineId));

        var refused = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("commissionArticle", refused.GetProperty("code").GetString());
        Assert.Equal([lineId], LineIds(refused));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        Assert.Empty(await _api.Entries(draft.Id));
    }
}
