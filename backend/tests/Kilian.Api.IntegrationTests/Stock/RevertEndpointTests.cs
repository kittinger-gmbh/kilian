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
/// <c>POST /api/stock-movements/{id}/revert</c> (User story 7, research R7): the "Storno" correction draft with the opposite lines, the
/// <c>reverts</c> and <c>revertedBy</c> links, the single revert per movement (<c>alreadyReverted</c>), the refusal for drafts
/// (<c>notFinalized</c>), the fixed reason of a revert, and the finalization of a revert under the normal stock rules.
/// </summary>
public sealed class RevertEndpointTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public RevertEndpointTests(KilianFactory factory) => _api = new StockApi(factory);

    private static Task<HttpResponseMessage> Revert(HttpClient client, Guid id) =>
        client.PostAsync($"{MovementsUrl}/{id}/revert", null);

    private static async Task<JsonElement> Refusal(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    /// <summary>A delivery of 5 candles into one location, finalized; returns the movement id and the article.</summary>
    private async Task<(Guid Movement, Guid Article, Guid Location, ArticleApi.Seed Seed)> FinalizedDelivery(HttpClient admin)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
        var finalize = await _api.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, finalize.StatusCode);
        return (draft.Id, article, location, seed);
    }

    [Fact]
    public async Task RevertOfAFinalizedDelivery_CreatesACorrectionDraftWithTheOppositeLines()
    {
        using var admin = _api.Admin();
        var (original, article, location, _) = await FinalizedDelivery(admin);

        var response = await Revert(admin, original);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var body = await ArticleApi.ReadJson(response);
        Assert.Equal("correction", body.GetProperty("type").GetString());
        Assert.Equal("draft", body.GetProperty("status").GetString());
        Assert.Equal("Storno", body.GetProperty("reason").GetProperty("name").GetString());
        Assert.Equal("reversal", body.GetProperty("reason").GetProperty("fixedKind").GetString());
        Assert.Equal(original, body.GetProperty("reverts").GetProperty("id").GetGuid());
        Assert.Equal("finalized", body.GetProperty("reverts").GetProperty("status").GetString());
        Assert.Equal("delivery", body.GetProperty("reverts").GetProperty("type").GetString());
        Assert.True(body.GetProperty("reverts").TryGetProperty("createdAt", out _));
        Assert.False(body.GetProperty("reverts").TryGetProperty("number", out _));
        Assert.False(body.TryGetProperty("number", out _));
        var line = Assert.Single(body.GetProperty("lines").EnumerateArray());
        Assert.Equal(article, line.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(location, line.GetProperty("location").GetProperty("id").GetGuid());
        Assert.Equal(-5m, line.GetProperty("quantity").GetDecimal());
        Assert.Equal("change", line.GetProperty("enteredAs").GetString());
        Assert.Equal(5m, line.GetProperty("baseStock").GetDecimal());
    }

    [Fact]
    public async Task TheOriginal_ShowsTheRevertDraftThenTheFinalizedRevert()
    {
        using var admin = _api.Admin();
        var (original, _, _, _) = await FinalizedDelivery(admin);
        var revert = await ArticleApi.ReadJson(await Revert(admin, original));
        var revertId = revert.GetProperty("id").GetGuid();

        var draftView = await ArticleApi.ReadJson(await _api.Get(admin, original));
        Assert.Equal(revertId, draftView.GetProperty("revertedBy").GetProperty("id").GetGuid());
        Assert.Equal("draft", draftView.GetProperty("revertedBy").GetProperty("status").GetString());

        var etag = revert.GetProperty("etag").GetString()!;
        var finalize = await _api.Finalize(admin, revertId, etag);
        Assert.Equal(HttpStatusCode.OK, finalize.StatusCode);

        var finalView = await ArticleApi.ReadJson(await _api.Get(admin, original));
        Assert.Equal(revertId, finalView.GetProperty("revertedBy").GetProperty("id").GetGuid());
        Assert.Equal("finalized", finalView.GetProperty("revertedBy").GetProperty("status").GetString());
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task SecondRevert_IsAlreadyReverted_WithTheExistingRevert()
    {
        using var admin = _api.Admin();
        var (original, _, _, _) = await FinalizedDelivery(admin);
        var revert = await ArticleApi.ReadJson(await Revert(admin, original));

        var second = await Refusal(await Revert(admin, original), HttpStatusCode.Conflict);

        Assert.Equal("alreadyReverted", second.GetProperty("code").GetString());
        Assert.Equal(revert.GetProperty("id").GetGuid(), second.GetProperty("movement").GetProperty("id").GetGuid());
        var existing = second.GetProperty("movement");
        Assert.Equal("correction", existing.GetProperty("type").GetString());
        Assert.Equal("draft", existing.GetProperty("status").GetString());
        Assert.Equal(revert.GetProperty("created").GetProperty("at").GetDateTimeOffset(), existing.GetProperty("createdAt").GetDateTimeOffset());
        Assert.False(existing.TryGetProperty("number", out _));
    }

    [Fact]
    public async Task DiscardingTheRevertDraft_FreesTheSlot()
    {
        using var admin = _api.Admin();
        var (original, _, _, _) = await FinalizedDelivery(admin);
        var revert = await ArticleApi.ReadJson(await Revert(admin, original));
        var discarded = await _api.Discard(admin, revert.GetProperty("id").GetGuid(), revert.GetProperty("etag").GetString()!);
        Assert.Equal(HttpStatusCode.NoContent, discarded.StatusCode);

        var again = await Revert(admin, original);

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task RevertOfADraft_IsNotFinalized()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));

        var refusal = await Refusal(await Revert(admin, draft.Id), HttpStatusCode.Conflict);

        Assert.Equal("notFinalized", refusal.GetProperty("code").GetString());
    }

    [Fact]
    public async Task RevertOfAnUnknownMovement_IsNotFound()
    {
        using var admin = _api.Admin();

        var response = await Revert(admin, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ReasonOfARevert_CannotBeChanged()
    {
        using var admin = _api.Admin();
        var (original, article, location, _) = await FinalizedDelivery(admin);
        var revert = await ArticleApi.ReadJson(await Revert(admin, original));
        var reason = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = UniqueName("Bruch") });
        var reasonId = (await ArticleApi.ReadJson(reason)).GetProperty("id").GetGuid();
        var revertLineId = revert.GetProperty("lines").EnumerateArray().First().GetProperty("id").GetString();
        var document = new JsonObject
        {
            ["reasonId"] = reasonId.ToString(),
            ["lines"] = new JsonArray((JsonNode)new JsonObject
            {
                ["id"] = revertLineId,
                ["articleId"] = article.ToString(),
                ["locationId"] = location.ToString(),
                ["quantity"] = -5,
                ["enteredAs"] = "change",
                ["baseStock"] = 5,
            }),
        };

        var saved = await _api.Save(admin, revert.GetProperty("id").GetGuid(), revert.GetProperty("etag").GetString()!, document);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var body = await ArticleApi.ReadJson(saved);
        Assert.Equal("Storno", body.GetProperty("reason").GetProperty("name").GetString());
    }

    [Fact]
    public async Task FinalizingARevert_IsRefusedWhenItWouldMakeStockNegative()
    {
        using var admin = _api.Admin();
        var (original, article, location, seed) = await FinalizedDelivery(admin);
        var reason = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = UniqueName("Bruch") });
        var reasonId = (await ArticleApi.ReadJson(reason)).GetProperty("id").GetGuid();
        var loss = await _api.CreateDraft(admin, new JsonObject
        {
            ["type"] = "correction",
            ["reasonId"] = reasonId.ToString(),
            ["lines"] = new JsonArray((JsonNode)new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(),
                ["articleId"] = article.ToString(),
                ["locationId"] = location.ToString(),
                ["quantity"] = -4,
                ["enteredAs"] = "change",
            }),
        });
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, loss.Id, loss.ETag)).StatusCode);
        var revert = await ArticleApi.ReadJson(await Revert(admin, original));

        var finalize = await _api.Finalize(admin, revert.GetProperty("id").GetGuid(), revert.GetProperty("etag").GetString()!);

        var refusal = await Refusal(finalize, HttpStatusCode.Conflict);
        Assert.Equal("insufficientStock", refusal.GetProperty("code").GetString());
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task RevertOfATransfer_AddsBackAtTheSourceAndTakesFromTheDestination()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, source, 10m);
        var transfer = await _api.CreateDraft(admin, new JsonObject
        {
            ["type"] = "transfer",
            ["sourceLocationId"] = source.ToString(),
            ["destinationLocationId"] = destination.ToString(),
            ["lines"] = new JsonArray((JsonNode)new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(),
                ["articleId"] = article.ToString(),
                ["quantity"] = 3,
            }),
        });
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, transfer.Id, transfer.ETag)).StatusCode);
        var revert = await ArticleApi.ReadJson(await Revert(admin, transfer.Id));
        var revertId = revert.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, revertId, revert.GetProperty("etag").GetString()!)).StatusCode);

        var entries = await _api.Entries(revertId);

        Assert.Contains((article, source, 3m), entries);
        Assert.Contains((article, destination, -3m), entries);
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task History_RecordsTheRevertLink()
    {
        using var admin = _api.Admin();
        var (original, _, _, _) = await FinalizedDelivery(admin);
        var revert = await ArticleApi.ReadJson(await Revert(admin, original));

        var history = await _api.History(admin, revert.GetProperty("id").GetGuid());

        var created = history.EnumerateArray().Single(e => e.GetProperty("event").GetString() == "Created");
        var reverts = Changes(created).Single(c => c.GetProperty("field").GetString() == "reverts").GetProperty("new");
        Assert.Equal(original, reverts.GetProperty("id").GetGuid());
        Assert.Equal("delivery", reverts.GetProperty("type").GetString());
        Assert.True(reverts.TryGetProperty("createdAt", out _));
        Assert.False(reverts.TryGetProperty("name", out _));
    }
}
