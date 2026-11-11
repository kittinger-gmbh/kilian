using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Draft lifecycle (User story 3, research R4, R7, data-model "History"): drafts are shared between users, a discarded draft leaves its
/// history but no rows, its number is never reused, and the precondition and state refusals of discard and save.
/// </summary>
public sealed class DraftLifecycleTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public DraftLifecycleTests(KilianFactory factory) => _api = new StockApi(factory);

    /// <summary>A saved draft with one line (article, one location), started by the Admin client.</summary>
    private async Task<(ArticleApi.Seed Seed, Guid Location, Guid Article, Guid Line, Stored Draft)> SavedDraft(HttpClient admin)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var line = Guid.CreateVersion7();
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(line, article, (location, "3"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return (seed, location, article, line, new Stored(draft.Id, saved.Headers.ETag!.Tag, default));
    }

    [Fact]
    public async Task SharedDraft_CanBeReadSavedFinalizedAndDiscardedByAnotherUser()
    {
        using var admin = _api.Admin();
        var (seed, location, article, line, draft) = await SavedDraft(admin);
        using var other = _api.OtherUser("22222222-2222-2222-2222-222222222222");

        var read = await _api.Get(other, draft.Id);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var saved = await _api.Save(other, draft.Id, read.Headers.ETag!.Tag, Delivery(seed.VendorId, [location], Line(line, article, (location, "5"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var finalized = await _api.Finalize(other, draft.Id, saved.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);
        Assert.Equal("finalized", await _api.StatusOf(draft.Id));

        var second = await _api.CreateDraft(other, Delivery(seed.VendorId, [location]));
        var discarded = await _api.Discard(other, second.Id, second.ETag);
        Assert.Equal(HttpStatusCode.NoContent, discarded.StatusCode);
    }

    [Fact]
    public async Task Discard_ByAnotherUser_RemovesTheDraftRowsAndLinesAndKeepsTheHistory()
    {
        using var admin = _api.Admin();
        var (_, location, article, line, draft) = await SavedDraft(admin);
        using var other = _api.OtherUser("33333333-3333-3333-3333-333333333333");

        var response = await _api.Discard(other, draft.Id, draft.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE Id = @id", ("@id", draft.Id)));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM StockMovementLines WHERE Id = @id", ("@id", line)));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM StockMovementLocations WHERE MovementId = @id", ("@id", draft.Id)));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM StockMovementLineCounts WHERE LineId = @id", ("@id", line)));

        var history = await _api.History(admin, draft.Id);
        Assert.Equal(["Deleted", "Changed", "Created"], StockApi.Events(history));
        var deleted = history[0];
        var changes = StockApi.Changes(deleted);
        var lineChange = Assert.Single(changes);
        Assert.Equal("line", lineChange.GetProperty("field").GetString());
        Assert.False(lineChange.TryGetProperty("new", out var newValue) && newValue.ValueKind != JsonValueKind.Null);
        var snapshot = lineChange.GetProperty("old");
        Assert.Equal(article, snapshot.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(location, snapshot.GetProperty("counts")[0].GetProperty("location").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Discard_ThenRead_IsNotFound_ButHistoryStillWorks()
    {
        using var admin = _api.Admin();
        var (_, _, _, _, draft) = await SavedDraft(admin);
        await _api.Discard(admin, draft.Id, draft.ETag);

        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get(admin, draft.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{MovementsUrl}/{draft.Id}/history")).StatusCode);
    }

    [Fact]
    public async Task Movements_HaveNoNumber_InTheResponseTheHistoryOrTheDatabase()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);

        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));

        Assert.False(draft.Body.TryGetProperty("number", out _));
        Assert.False((await ArticleApi.ReadJson(await _api.Get(admin, draft.Id))).TryGetProperty("number", out _));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('StockMovements') AND name = 'Number'"));
    }

    [Fact]
    public async Task Database_HasNoNumberIndexes_AndOrdersFinalizedMovementsByFinalizationTimeThenId()
    {
        var numberIndexes = await _api.Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID('StockMovements') AND c.name = 'Number'");
        var listIndex = await _api.Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes i WHERE i.object_id = OBJECT_ID('StockMovements') AND i.name = 'IX_StockMovements_Status_EffectiveAt_Id' " +
            "AND (SELECT COUNT(*) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0) = 3");

        Assert.Equal(0, numberIndexes);
        Assert.Equal(1, listIndex);
    }

    [Fact]
    public async Task Discard_WithAStaleETag_IsPreconditionFailedWithTheCurrentMovement()
    {
        using var admin = _api.Admin();
        var (seed, location, article, line, draft) = await SavedDraft(admin);
        var newer = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(line, article, (location, "7"))));
        Assert.Equal(HttpStatusCode.OK, newer.StatusCode);

        var response = await _api.Discard(admin, draft.Id, draft.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        var body = await ArticleApi.ReadJson(response);
        Assert.Equal(draft.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(newer.Headers.ETag!.Tag, body.GetProperty("etag").GetString());
        Assert.Equal(newer.Headers.ETag!.Tag, response.Headers.ETag!.Tag);
        Assert.Equal(7m, body.GetProperty("lines")[0].GetProperty("counts")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
    }

    [Fact]
    public async Task Discard_WithoutIfMatch_IsPreconditionRequired()
    {
        using var admin = _api.Admin();
        var (_, _, _, _, draft) = await SavedDraft(admin);

        var response = await admin.SendAsync(Json(HttpMethod.Delete, $"{MovementsUrl}/{draft.Id}"));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
    }

    [Fact]
    public async Task Discard_OfAFinalizedMovement_IsNotDraft()
    {
        using var admin = _api.Admin();
        var (_, _, _, _, draft) = await SavedDraft(admin);
        var finalized = await _api.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);

        var response = await _api.Discard(admin, draft.Id, finalized.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notDraft", (await ArticleApi.ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal("finalized", await _api.StatusOf(draft.Id));
    }

    [Fact]
    public async Task Save_OfADiscardedDraft_IsNotFound()
    {
        using var admin = _api.Admin();
        var (seed, location, _, _, draft) = await SavedDraft(admin);
        var discarded = await _api.Discard(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.NoContent, discarded.StatusCode);

        var response = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location]));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Finalize_OfADiscardedDraft_IsNotFound()
    {
        using var admin = _api.Admin();
        var (_, _, _, _, draft) = await SavedDraft(admin);
        await _api.Discard(admin, draft.Id, draft.ETag);

        var response = await _api.Finalize(admin, draft.Id, draft.ETag);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
