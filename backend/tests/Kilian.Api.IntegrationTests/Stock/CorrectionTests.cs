using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Corrections (User story 6, research R6 step 5 and 6, data-model "Validation codes"): create and save with the reason rules and the
/// stock per line, finalize with ledger rows per line, the refusals that write nothing (<c>insufficientStock</c>, <c>zeroQuantity</c>,
/// <c>stockChanged</c>), and the recalculation of a line entered as a new count.
/// </summary>
public sealed class CorrectionTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public CorrectionTests(KilianFactory factory) => _api = new StockApi(factory);

    /// <summary>A correction document: the reason (or null) and the lines.</summary>
    private static JsonObject Correction(Guid? reason, params JsonObject[] lines) => new()
    {
        ["type"] = "correction",
        ["reasonId"] = reason?.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    /// <summary>
    /// A correction line as the editor sends it: the location, the signed change and how it was entered, with the stock it was entered
    /// against (needed for a new count).
    /// </summary>
    private static JsonObject CorrectionLine(Guid id, Guid article, Guid location, string change, string enteredAs, string? baseStock = null)
    {
        var line = new JsonObject
        {
            ["id"] = id.ToString(),
            ["articleId"] = article.ToString(),
            ["locationId"] = location.ToString(),
            ["quantity"] = JsonNode.Parse(change),
            ["enteredAs"] = enteredAs,
        };
        if (baseStock is not null)
        {
            line["baseStock"] = JsonNode.Parse(baseStock);
        }

        return line;
    }

    private static async Task<JsonElement> Refusal(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    /// <summary>An Admin-created reason; returns its id and ETag.</summary>
    private static async Task<(Guid Id, string ETag)> CreateReason(HttpClient admin, string? name = null)
    {
        var response = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = name ?? UniqueName("Bruch") });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    /// <summary>Two articles with stock: 10 of the first on the shelf, 4 of the second in the cellar.</summary>
    private sealed record Scenario(
        ArticleApi.Seed Seed,
        Guid Shelf,
        Guid Cellar,
        Guid ArticleA,
        Guid ArticleB,
        Guid Reason);

    private async Task<Scenario> Stocked(HttpClient admin)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var (shelf, _) = await _api.CreateLocation(admin);
        var (cellar, _) = await _api.CreateLocation(admin);
        var (articleA, _, _) = await _api.CreateArticle(admin, seed);
        var (articleB, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, articleA, shelf, 10m);
        await _api.InsertFinalizedDelivery(seed.VendorId, articleB, cellar, 4m);
        var (reason, _) = await CreateReason(admin);
        return new Scenario(seed, shelf, cellar, articleA, articleB, reason);
    }

    // ---- create and save

    [Fact]
    public async Task Create_WithoutReason_StartsADraft()
    {
        using var admin = _api.Admin();

        var draft = await _api.CreateDraft(admin, Correction(null));

        Assert.Equal("correction", draft.Body.GetProperty("type").GetString());
        Assert.Equal("draft", draft.Body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, draft.Body.GetProperty("reason").ValueKind);
    }

    [Fact]
    public async Task Create_WithAFixedReason_IsNotAllowed()
    {
        using var admin = _api.Admin();

        var response = await _api.Create(admin, Correction(MovementReason.PurchaseId));

        var problem = await Refusal(response, HttpStatusCode.Conflict);
        Assert.Equal(["notAllowed"], problem.GetProperty("errors").GetProperty("reasonId").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Create_WithTheInventoryReason_IsNotAllowed()
    {
        using var admin = _api.Admin();

        var response = await _api.Create(admin, Correction(MovementReason.InventoryId));

        var problem = await Refusal(response, HttpStatusCode.Conflict);
        Assert.Equal(["notAllowed"], problem.GetProperty("errors").GetProperty("reasonId").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Save_WithAnAdminReason_ShowsItAsTheReason()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Correction(null));

        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(scenario.Reason));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var body = await ArticleApi.ReadJson(saved);
        Assert.Equal(scenario.Reason, body.GetProperty("reason").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Save_WithAFixedReason_IsNotAllowed()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));

        var response = await _api.Save(admin, draft.Id, draft.ETag, Correction(MovementReason.ReversalId));

        var problem = await Refusal(response, HttpStatusCode.Conflict);
        Assert.Equal(["notAllowed"], problem.GetProperty("errors").GetProperty("reasonId").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Save_WithADeactivatedReason_IsInactive()
    {
        using var admin = _api.Admin();
        await Stocked(admin);
        var (reason, etag) = await CreateReason(admin);
        var deactivated = await admin.SendAsync(Json(HttpMethod.Put, $"/api/movement-reasons/{reason}/active", new JsonObject { ["isActive"] = false }, etag));
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var draft = await _api.CreateDraft(admin, Correction(null));

        var response = await _api.Save(admin, draft.Id, draft.ETag, Correction(reason));

        var problem = await Refusal(response, HttpStatusCode.Conflict);
        Assert.Equal(["inactive"], problem.GetProperty("errors").GetProperty("reasonId").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Save_LineAtADeactivatedLocation_IsInactive()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var (empty, emptyETag) = await _api.CreateLocation(admin);
        var deactivated = await _api.DeactivateLocation(admin, empty, emptyETag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));

        var response = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(Guid.CreateVersion7(), scenario.ArticleA, empty, "1", "change")));

        var problem = await Refusal(response, HttpStatusCode.Conflict);
        Assert.Equal(["inactive"], problem.GetProperty("errors").GetProperty("lines[0].locationId").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Save_ShowsTheStockAtTheLineLocationAsAvailable()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));
        var line = Guid.CreateVersion7();

        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(line, scenario.ArticleA, scenario.Shelf, "-2", "change", "10")));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var body = await ArticleApi.ReadJson(saved);
        var stored = body.GetProperty("lines")[0];
        Assert.Equal(10m, stored.GetProperty("available").GetDecimal());
        Assert.Equal(-2m, stored.GetProperty("quantity").GetDecimal());
        Assert.Equal("change", stored.GetProperty("enteredAs").GetString());
    }

    // ---- finalize

    [Fact]
    public async Task Finalize_TwoLines_BooksEachChangeAtItsLocation()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var lineA = Guid.CreateVersion7();
        var lineB = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(lineA, scenario.ArticleA, scenario.Shelf, "-2", "change", "10"),
            CorrectionLine(lineB, scenario.ArticleB, scenario.Cellar, "3", "change", "4")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var response = await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("finalized", (await ArticleApi.ReadJson(response)).GetProperty("status").GetString());
        var entries = await _api.Entries(draft.Id);
        Assert.Equal(2, entries.Count);
        Assert.Contains((scenario.ArticleA, scenario.Shelf, -2m), entries);
        Assert.Contains((scenario.ArticleB, scenario.Cellar, 3m), entries);
        await _api.AssertNoNegativeStock();
    }

    private static async Task<Guid> CreateDirectedReason(HttpClient admin, string direction)
    {
        var response = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = UniqueName("Richtung"), correctionDirection = direction });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid();
    }

    [Theory]
    [InlineData("decrease", "3", "directionNotAllowed")]
    [InlineData("increase", "-2", "directionNotAllowed")]
    [InlineData("decrease", "-2", null)]
    [InlineData("increase", "3", null)]
    public async Task Finalize_ChecksTheDirectionOfTheReason(string direction, string change, string? refusal)
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var reason = await CreateDirectedReason(admin, direction);
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Correction(reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            reason,
            CorrectionLine(line, scenario.ArticleA, scenario.Shelf, change, "change", "10")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var response = await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag);

        if (refusal is null)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return;
        }

        var body = await Refusal(response, HttpStatusCode.Conflict);
        Assert.Equal(refusal, body.GetProperty("code").GetString());
        Assert.Equal([line], body.GetProperty("lineIds").EnumerateArray().Select(e => e.GetGuid()));
        Assert.Equal(direction, body.GetProperty("direction").GetString());
        Assert.Empty(await _api.Entries(draft.Id));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
    }

    [Fact]
    public async Task Finalize_ReasonDirectionChangedAfterSave_IsCaughtAtFinalize()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var name = UniqueName("Spaeter");
        var post = await admin.PostAsJsonAsync("/api/movement-reasons", new { name });
        var reason = (await ArticleApi.ReadJson(post)).GetProperty("id").GetGuid();
        var etag = post.Headers.ETag!.Tag;
        var draft = await _api.CreateDraft(admin, Correction(reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            reason,
            CorrectionLine(Guid.CreateVersion7(), scenario.ArticleA, scenario.Shelf, "3", "change", "10")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var update = await admin.SendAsync(StockApi.Json(
            HttpMethod.Put,
            $"/api/movement-reasons/{reason}",
            new JsonObject { ["name"] = name, ["correctionDirection"] = "decrease" },
            etag));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("directionNotAllowed", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Save_WithLinesAgainstTheDirection_IsAllowedForADraft()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var reason = await CreateDirectedReason(admin, "decrease");
        var draft = await _api.CreateDraft(admin, Correction(null));

        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            reason,
            CorrectionLine(Guid.CreateVersion7(), scenario.ArticleA, scenario.Shelf, "3", "change", "10")));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    [Fact]
    public async Task Finalize_BelowZero_IsInsufficientStockAndWritesNothing()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(line, scenario.ArticleA, scenario.Shelf, "-11", "change", "10")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("insufficientStock", body.GetProperty("code").GetString());
        var refused = body.GetProperty("lines")[0];
        Assert.Equal(line, refused.GetProperty("lineId").GetGuid());
        Assert.Equal(10m, refused.GetProperty("available").GetDecimal());
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        Assert.Empty(await _api.Entries(draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_ZeroChange_IsZeroQuantity()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(line, scenario.ArticleA, scenario.Shelf, "0", "change", "10")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("zeroQuantity", body.GetProperty("code").GetString());
        Assert.Equal([line], body.GetProperty("lineIds").EnumerateArray().Select(l => l.GetGuid()));
        Assert.Empty(await _api.Entries(draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutReason_IsIncomplete()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Correction(null));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            null,
            CorrectionLine(Guid.CreateVersion7(), scenario.ArticleA, scenario.Shelf, "-1", "change")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("incomplete", body.GetProperty("code").GetString());
        Assert.Equal(["reason"], body.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_NewCountWhoseStockChangedMeanwhile_IsStockChanged_ThenRecalculatedAndFinalized()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(line, scenario.ArticleA, scenario.Shelf, "-2", "newCount", "10")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        // Another movement is finalized in between: 5 more pieces on the shelf, so the stock is 15 and the new count 8 means −7 now.
        await _api.InsertFinalizedDelivery(scenario.Seed.VendorId, scenario.ArticleA, scenario.Shelf, 5m);

        var refused = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("stockChanged", refused.GetProperty("code").GetString());
        var changed = refused.GetProperty("lines")[0];
        Assert.Equal(line, changed.GetProperty("lineId").GetGuid());
        Assert.Equal(10m, changed.GetProperty("baseStock").GetDecimal());
        Assert.Equal(15m, changed.GetProperty("currentStock").GetDecimal());
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        Assert.Empty(await _api.Entries(draft.Id));

        // The user takes the new stock as base and the change is recalculated from the new count (8).
        var recalculated = await _api.Save(admin, draft.Id, saved.Headers.ETag!.Tag, Correction(
            scenario.Reason,
            CorrectionLine(line, scenario.ArticleA, scenario.Shelf, "-7", "newCount", "15")));
        Assert.Equal(HttpStatusCode.OK, recalculated.StatusCode);

        var finalized = await _api.Finalize(admin, draft.Id, recalculated.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);
        Assert.Contains((scenario.ArticleA, scenario.Shelf, -7m), await _api.Entries(draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_ChangeLineWhoseStockChangedMeanwhile_KeepsItsChange()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Correction(scenario.Reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(
            scenario.Reason,
            CorrectionLine(Guid.CreateVersion7(), scenario.ArticleA, scenario.Shelf, "-3", "change", "10")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await _api.InsertFinalizedDelivery(scenario.Seed.VendorId, scenario.ArticleA, scenario.Shelf, 5m);

        var response = await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains((scenario.ArticleA, scenario.Shelf, -3m), await _api.Entries(draft.Id));
        await _api.AssertNoNegativeStock();
    }
}
