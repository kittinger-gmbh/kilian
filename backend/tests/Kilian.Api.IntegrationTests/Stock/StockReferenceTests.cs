using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Stock references of articles (User story 6, research R9, data-model "Validation codes"): an article that only appears in drafts can
/// be deleted (its draft lines lose the article and finalizing names them as <c>articleDeleted</c>); an article with finalized
/// movements is refused with <c>hasStockMovements</c> and the number of movements. The vendor refusal (<c>hasStockMovements</c> for a
/// vendor in a delivery) is covered by <c>Vendors/DeleteVendorTests.cs</c>.
/// </summary>
public sealed class StockReferenceTests : IClassFixture<KilianFactory>
{
    private const int ArticleHistoryType = 4; // HistoryEntityType.Article

    private readonly StockApi _api;

    public StockReferenceTests(KilianFactory factory) => _api = new StockApi(factory);

    private static Task<HttpResponseMessage> DeleteArticle(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Json(HttpMethod.Delete, $"{ArticlesUrl}/{id}", null, ifMatch));

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>A delivery of the article into the given locations, saved and finalized; returns the movement id.</summary>
    private async Task<Guid> FinalizedDelivery(HttpClient admin, ArticleApi.Seed seed, Guid article, params (Guid Location, string Quantity)[] counts)
    {
        var locations = counts.Select(c => c.Location).ToArray();
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, locations));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, locations, Line(Guid.CreateVersion7(), article, counts)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var finalized = await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);
        return draft.Id;
    }

    private Task<int> ArticleHistoryCount(Guid id) =>
        _api.Scalar<int>($"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {ArticleHistoryType} AND EntityId = @id", ("@id", id));

    private Task<int> ArticleRowCount(Guid id) =>
        _api.Scalar<int>("SELECT COUNT(*) FROM Articles WHERE Id = @id", ("@id", id));

    private Task<int> LedgerRowCount(Guid articleId) =>
        _api.Scalar<int>("SELECT COUNT(*) FROM StockEntries WHERE ArticleId = @id", ("@id", articleId));

    [Fact]
    public async Task ArticleOnlyInADraft_CanBeDeleted_TheLineLosesTheArticle_AndFinalizeNamesIt()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, etag, _) = await _api.CreateArticle(admin, seed);
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(line, article, (location, "3"))));

        var deleted = await DeleteArticle(admin, article, etag);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await ArticleRowCount(article));
        var stored = await ArticleApi.ReadJson(await _api.Get(admin, draft.Id));
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("lines")[0].GetProperty("article").ValueKind);
        Assert.Equal(1, await _api.LineCount(draft.Id));

        var finalize = await _api.Finalize(admin, draft.Id, draft.ETag);

        Assert.Equal(HttpStatusCode.Conflict, finalize.StatusCode);
        var problem = await ReadJson(finalize);
        Assert.Equal("articleDeleted", problem.GetProperty("code").GetString());
        Assert.Equal([line], problem.GetProperty("lineIds").EnumerateArray().Select(l => l.GetGuid()));
        Assert.Empty(await _api.Entries(draft.Id));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
    }

    [Fact]
    public async Task ArticleWithAFinalizedDelivery_Is409HasStockMovementsWithTheCount_AndNothingChanges()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, etag, _) = await _api.CreateArticle(admin, seed);
        await FinalizedDelivery(admin, seed, article, (location, "4"));
        var history = await ArticleHistoryCount(article);
        var ledger = await LedgerRowCount(article);

        var response = await DeleteArticle(admin, article, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasStockMovements", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await ArticleRowCount(article));
        Assert.Equal(history, await ArticleHistoryCount(article));
        Assert.Equal(ledger, await LedgerRowCount(article));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{ArticlesUrl}/{article}")).StatusCode);
    }

    [Fact]
    public async Task Count_IsOfMovements_NotOfLedgerRows_AndRevertsCount()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (shelf, _) = await _api.CreateLocation(admin);
        var (cellar, _) = await _api.CreateLocation(admin);
        var (article, _, etag, _) = await _api.CreateArticle(admin, seed);

        // One movement with two ledger rows (one per location), then a second movement with one row.
        await FinalizedDelivery(admin, seed, article, (shelf, "2"), (cellar, "1"));
        var second = await FinalizedDelivery(admin, seed, article, (shelf, "5"));
        Assert.Equal(2, (await ReadJson(await DeleteArticle(admin, article, etag))).GetProperty("count").GetInt32());

        // The revert of the second movement is a movement of its own. As a draft it has no ledger rows, so it does not count yet;
        // once finalized it does.
        var reverted = await admin.PostAsync($"{MovementsUrl}/{second}/revert", null);
        Assert.Equal(HttpStatusCode.Created, reverted.StatusCode);
        var revertId = (await ArticleApi.ReadJson(reverted)).GetProperty("id").GetGuid();
        Assert.Equal(2, (await ReadJson(await DeleteArticle(admin, article, etag))).GetProperty("count").GetInt32());

        var finalized = await _api.Finalize(admin, revertId, reverted.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);

        Assert.Equal(3, (await ReadJson(await DeleteArticle(admin, article, etag))).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task StaleETag_Is412_BeforeTheStockCheck()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, etag, _) = await _api.CreateArticle(admin, seed);
        await FinalizedDelivery(admin, seed, article, (location, "1"));
        var renamed = await admin.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticlesUrl}/{article}", etag, ArticleApi.Body(seed, ArticleApi.UniqueName()).ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var stale = await DeleteArticle(admin, article, etag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(1, await ArticleRowCount(article));
    }

    [Fact]
    public async Task DeleteRacingAFinalize_EitherDeletes_OrIsRefusedAndTheDeliveryBooks()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, etag, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.CreateVersion7(), article, (location, "2"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var draftETag = saved.Headers.ETag!.Tag;
        using var deleter = _api.Admin();
        using var finalizer = _api.Admin();
        using var gate = new ManualResetEventSlim(false);

        Task<HttpResponseMessage> Send(Func<Task<HttpResponseMessage>> action) => Task.Run(() =>
        {
            gate.Wait();
            return action();
        });

        var delete = Send(() => DeleteArticle(deleter, article, etag));
        var finalize = Send(() => _api.Finalize(finalizer, draft.Id, draftETag));
        gate.Set();
        var deleteResponse = await delete;
        var finalizeResponse = await finalize;

        if (deleteResponse.StatusCode == HttpStatusCode.NoContent)
        {
            Assert.Equal(HttpStatusCode.Conflict, finalizeResponse.StatusCode);
            Assert.Equal("articleDeleted", (await ReadJson(finalizeResponse)).GetProperty("code").GetString());
            Assert.Equal(0, await LedgerRowCount(article));
            Assert.Equal(0, await ArticleRowCount(article));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, deleteResponse.StatusCode);
            Assert.Equal("hasStockMovements", (await ReadJson(deleteResponse)).GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.OK, finalizeResponse.StatusCode);
            Assert.Equal(1, await LedgerRowCount(article));
            Assert.Equal(1, await ArticleRowCount(article));
        }
    }
}
