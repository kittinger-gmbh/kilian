using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Deactivated articles get no new movements (change plan C13): a save refuses lines that are new in it (409 <c>articleInactive</c>),
/// lines already in the draft still save, and finalize refuses every such line, also in a revert draft.
/// </summary>
public sealed class ArticleInactiveTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public ArticleInactiveTests(KilianFactory factory) => _api = new StockApi(factory);

    /// <summary>Deactivates directly in the database: the API refuses it for articles in stock (C10), which a revert test needs.</summary>
    private Task Deactivate(Guid article) =>
        _api.Scalar<int>("UPDATE Articles SET IsActive = 0 WHERE Id = @id; SELECT 1", ("@id", article));

    private static async Task<JsonElement> Refusal(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private static Guid[] LineIds(JsonElement refusal) => refusal.GetProperty("lineIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();

    private static JsonObject Transfer(Guid source, Guid destination, params JsonObject[] lines) => new()
    {
        ["type"] = "transfer",
        ["sourceLocationId"] = source.ToString(),
        ["destinationLocationId"] = destination.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => l.DeepClone()).ToArray()),
    };

    private static JsonObject TransferLine(Guid id, Guid article) => new() { ["id"] = id.ToString(), ["articleId"] = article.ToString(), ["quantity"] = 1 };

    private static JsonObject Correction(Guid reason, params JsonObject[] lines) => new()
    {
        ["type"] = "correction",
        ["reasonId"] = reason.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => l.DeepClone()).ToArray()),
    };

    private static JsonObject CorrectionLine(Guid id, Guid article, Guid location) => new()
    {
        ["id"] = id.ToString(),
        ["articleId"] = article.ToString(),
        ["locationId"] = location.ToString(),
        ["quantity"] = 1,
        ["enteredAs"] = "change",
    };

    private static async Task<Guid> CreateReason(HttpClient admin)
    {
        var response = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = UniqueName("Bruch") });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Delivery_SaveWithANewLineOfADeactivatedArticle_IsRefused_AndKeepsTheActiveLines()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (active, _, _) = await _api.CreateArticle(admin, seed);
        var (inactive, _, _) = await _api.CreateArticle(admin, seed);
        await Deactivate(inactive);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var activeLine = Line(Guid.NewGuid(), active, (location, "1"));
        var inactiveLine = Line(Guid.NewGuid(), inactive, (location, "1"));

        var refused = await Refusal(await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], activeLine, inactiveLine)));

        Assert.Equal("articleInactive", refused.GetProperty("code").GetString());
        Assert.Equal([inactiveLine["id"]!.GetValue<string>()], LineIds(refused).Select(g => g.ToString()));
        Assert.Equal(0, await _api.LineCount(draft.Id));
    }

    [Fact]
    public async Task Delivery_AnExistingLineWhoseArticleWasDeactivatedLater_StillSaves_ButCannotBeFinalized()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (second, _, _) = await _api.CreateArticle(admin, seed);
        var lineId = Guid.NewGuid();
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "1"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await Deactivate(article);

        var again = await _api.Save(admin, draft.Id, saved.Headers.ETag!.Tag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "1")), Line(Guid.NewGuid(), second, (location, "2"))));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var finalize = await Refusal(await _api.Finalize(admin, draft.Id, again.Headers.ETag!.Tag));

        Assert.Equal("articleInactive", finalize.GetProperty("code").GetString());
        Assert.Equal([lineId], LineIds(finalize));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        Assert.Empty(await _api.Entries(draft.Id));
    }

    [Fact]
    public async Task Transfer_NewLineWithADeactivatedArticle_IsRefused_AndFinalizeRefusesAnOldOne()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (stocked, _, _) = await _api.CreateArticle(admin, seed);
        var (inactive, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, stocked, source, 5m);
        await Deactivate(inactive);
        var draft = await _api.CreateDraft(admin, Transfer(source, destination));
        var newInactive = TransferLine(Guid.NewGuid(), inactive);

        var refused = await Refusal(await _api.Save(admin, draft.Id, draft.ETag, Transfer(source, destination, newInactive)));
        Assert.Equal("articleInactive", refused.GetProperty("code").GetString());
        Assert.Equal(0, await _api.LineCount(draft.Id));

        var line = TransferLine(Guid.NewGuid(), stocked);
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Transfer(source, destination, line));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await Deactivate(stocked);
        var finalize = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag));

        Assert.Equal("articleInactive", finalize.GetProperty("code").GetString());
        Assert.Equal([line["id"]!.GetValue<string>()], LineIds(finalize).Select(g => g.ToString()));
    }

    [Fact]
    public async Task Correction_NewLineWithADeactivatedArticle_IsRefused_AndFinalizeRefusesAnOldOne()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (inactive, _, _) = await _api.CreateArticle(admin, seed);
        await Deactivate(inactive);
        var reason = await CreateReason(admin);
        var draft = await _api.CreateDraft(admin, Correction(reason));

        var refused = await Refusal(await _api.Save(admin, draft.Id, draft.ETag, Correction(reason, CorrectionLine(Guid.NewGuid(), inactive, location))));
        Assert.Equal("articleInactive", refused.GetProperty("code").GetString());

        var line = CorrectionLine(Guid.NewGuid(), article, location);
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(reason, line));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await Deactivate(article);
        var finalize = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag));

        Assert.Equal("articleInactive", finalize.GetProperty("code").GetString());
        Assert.Equal([line["id"]!.GetValue<string>()], LineIds(finalize).Select(g => g.ToString()));
    }

    [Fact]
    public async Task RevertDraft_WithADeactivatedArticle_CannotBeFinalized()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var original = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, original.Id, original.ETag)).StatusCode);
        var revert = await admin.PostAsync($"{MovementsUrl}/{original.Id}/revert", null);
        Assert.Equal(HttpStatusCode.Created, revert.StatusCode);
        var body = await ArticleApi.ReadJson(revert);
        var revertId = body.GetProperty("id").GetGuid();
        var etag = body.GetProperty("etag").GetString()!;
        await Deactivate(article);

        var finalize = await Refusal(await _api.Finalize(admin, revertId, etag));

        Assert.Equal("articleInactive", finalize.GetProperty("code").GetString());
        Assert.Single(LineIds(finalize));
        Assert.Equal("draft", await _api.StatusOf(revertId));
    }
}
