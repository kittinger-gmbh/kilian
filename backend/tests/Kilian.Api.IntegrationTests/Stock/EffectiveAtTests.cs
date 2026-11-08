using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// The effective time of stock (research R3, data-model "StockMovements.EffectiveAt"): finalizing writes it on the movement and on every
/// ledger row, drafts have none, and the movement lists and the article's movements order and date by it. Back-dated effective times
/// are set straight in the tables, as the booking of an inventory does.
/// </summary>
public sealed class EffectiveAtTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly StockApi _api;

    public EffectiveAtTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new StockApi(factory);
    }

    /// <summary>A finalized delivery of one article into one location.</summary>
    private sealed record Finalized(Guid Id, Guid Article, Guid Location);

    /// <summary>A saved delivery of one article into one location, not finalized yet; returns the draft.</summary>
    private async Task<(Guid Article, Guid Location, Stored Draft)> SavedDelivery(HttpClient admin, ArticleApi.Seed seed, Guid? article = null, Guid? location = null)
    {
        var stockLocation = location ?? (await _api.CreateLocation(admin)).Id;
        var stockArticle = article ?? (await _api.CreateArticle(admin, seed)).Id;
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [stockLocation]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(
            seed.VendorId,
            [stockLocation],
            Line(Guid.CreateVersion7(), stockArticle, (stockLocation, "2"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return (stockArticle, stockLocation, new Stored(draft.Id, saved.Headers.ETag!.Tag, default));
    }

    private async Task<Finalized> FinalizedDelivery(HttpClient admin, ArticleApi.Seed seed, Guid? article = null, Guid? location = null)
    {
        var (stockArticle, stockLocation, draft) = await SavedDelivery(admin, seed, article, location);
        var response = await _api.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new Finalized(draft.Id, stockArticle, stockLocation);
    }

    private Task<DateTimeOffset> FinalizedAtOf(Guid movement) =>
        _api.Scalar<DateTimeOffset>("SELECT FinalizedAt FROM StockMovements WHERE Id = @id", ("@id", movement));

    private Task<DateTimeOffset> EffectiveAtOf(Guid movement) =>
        _api.Scalar<DateTimeOffset>("SELECT EffectiveAt FROM StockMovements WHERE Id = @id", ("@id", movement));

    /// <summary>Moves the effective time of a finalized movement and its ledger rows, as a back-dated booking would.</summary>
    private async Task BackDate(Guid movement, DateTimeOffset effectiveAt)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
                 {
                     "UPDATE StockMovements SET EffectiveAt = @at WHERE Id = @id",
                     "UPDATE StockEntries SET EffectiveAt = @at WHERE MovementId = @id",
                 })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("@id", movement);
            command.Parameters.AddWithValue("@at", effectiveAt);
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Finalize_WritesTheEffectiveAt_OnTheMovementAndOnEveryLedgerRow()
    {
        using var admin = _api.Admin();

        var seed = await _api.Articles.SeedMasterData(admin);
        var finalized = await FinalizedDelivery(admin, seed);

        var finalizedAt = await FinalizedAtOf(finalized.Id);
        Assert.Equal(finalizedAt, await EffectiveAtOf(finalized.Id));
        Assert.True(await _api.Scalar<int>("SELECT COUNT(*) FROM StockEntries WHERE MovementId = @id", ("@id", finalized.Id)) > 0);
        Assert.Equal(0, await _api.Scalar<int>(
            "SELECT COUNT(*) FROM StockEntries WHERE MovementId = @id AND EffectiveAt <> @at",
            ("@id", finalized.Id), ("@at", finalizedAt)));
    }

    [Fact]
    public async Task Draft_HasNoEffectiveAt()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (_, _, draft) = await SavedDelivery(admin, seed);

        Assert.Equal(1, await _api.Scalar<int>(
            "SELECT CASE WHEN EffectiveAt IS NULL THEN 1 ELSE 0 END FROM StockMovements WHERE Id = @id",
            ("@id", draft.Id)));
    }

    [Fact]
    public async Task ArticleMovements_CarryTheEffectiveAtAndNoInventoryRun_AndOrderByIt()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var first = await FinalizedDelivery(admin, seed);
        _factory.Time.Advance(TimeSpan.FromHours(1));
        var second = await FinalizedDelivery(admin, seed, first.Article, first.Location);
        // The first movement is back-dated after the second: the article's movements must list it first.
        var later = (await FinalizedAtOf(second.Id)).AddHours(1);
        await BackDate(first.Id, later);

        var response = await admin.GetAsync($"/api/articles/{first.Article}/stock-movements");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await ArticleApi.ReadJson(response)).GetProperty("items").EnumerateArray().ToList();
        var ids = items.Select(i => i.GetProperty("movement").GetProperty("id").GetGuid()).ToList();
        Assert.True(ids.IndexOf(first.Id) < ids.IndexOf(second.Id));
        var top = items[ids.IndexOf(first.Id)];
        Assert.Equal(later, top.GetProperty("finalizedAt").GetDateTimeOffset());
        Assert.Equal(later, top.GetProperty("movement").GetProperty("effectiveAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, top.GetProperty("movement").GetProperty("inventoryRun").ValueKind);
    }

    [Fact]
    public async Task MovementList_FinalizedSection_OrdersByEffectiveAtDescThenId()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var first = await FinalizedDelivery(admin, seed);
        _factory.Time.Advance(TimeSpan.FromHours(1));
        var second = await FinalizedDelivery(admin, seed);
        var later = (await FinalizedAtOf(second.Id)).AddHours(1);
        await BackDate(first.Id, later);

        var response = await admin.GetAsync("/api/stock-movements");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var finalized = (await ArticleApi.ReadJson(response)).GetProperty("finalized").GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetGuid())
            .ToList();
        Assert.True(finalized.IndexOf(first.Id) < finalized.IndexOf(second.Id));
    }
}
