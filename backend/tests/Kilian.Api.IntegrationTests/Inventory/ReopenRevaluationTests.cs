using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Reopening a closed run and the revaluation it brings (User story 6, research R6, contracts/openapi.yaml <c>getInventoryRevaluationPreview</c>
/// and <c>reopenInventoryRun</c>): the preview lists the non-adjusted entries of a closed run whose article default changed while it was closed;
/// it is empty for open and booked runs and when nothing changed. Reopening sets exactly these entries to the new default in its transaction,
/// leaves individually adjusted entries alone, and writes the history entry <c>Reopened {revaluedEntries}</c>. The clock stands on
/// <see cref="KilianFactory.FixedNow"/>; the closed runs are for <see cref="InventoryApi.Yesterday"/>.
/// </summary>
public sealed class ReopenRevaluationTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public ReopenRevaluationTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private static readonly DateTimeOffset BeforeAnyCutoff = new(2026, 3, 10, 8, 0, 0, TimeSpan.Zero);

    private Task<HttpResponseMessage> Preview(HttpClient client, Guid run) => client.GetAsync($"{InventoryApi.RunsUrl}/{run}/revaluation");

    private async Task<Guid> NewLocation(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    private async Task<Guid> NewArticle(HttpClient admin, ArticleApi.Seed seed, decimal? valuation)
    {
        var (id, _, _) = await _api.Stock.CreateArticle(admin, seed, StockApi.UniqueName("Neubewertung"));
        await _api.SetArticleValuation(id, valuation);
        return id;
    }

    /// <summary>Reads rows of a query; the mapping takes one row.</summary>
    private async Task<List<T>> Query<T>(string sql, Func<SqlDataReader, T> map, params (string Name, object Value)[] parameters)
    {
        var rows = new List<T>();
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    /// <summary>The stored valuation and adjusted flag of the entries of one article in one run.</summary>
    private async Task<(decimal Valuation, bool Adjusted)[]> EntriesOf(Guid run, Guid article) => (await Query(
        "SELECT Valuation, IsValuationAdjusted FROM InventoryEntries WHERE RunId = @run AND ArticleId = @article",
        r => (Valuation: r.GetDecimal(0), Adjusted: r.GetBoolean(1)),
        ("@run", run),
        ("@article", article))).ToArray();

    /// <summary>Marks the entries of an article as individually adjusted (the entry endpoints come with US2).</summary>
    private Task MarkAdjusted(Guid run, Guid article) => _api.Execute(
        "UPDATE InventoryEntries SET IsValuationAdjusted = 1 WHERE RunId = @run AND ArticleId = @article",
        ("@run", run),
        ("@article", article));

    private static JsonElement ItemFor(JsonElement body, Guid article) =>
        body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("article").GetProperty("id").GetGuid() == article);

    // ------------------------------------------------------------------ preview

    [Fact]
    public async Task Preview_IsAdminOnly()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);

        Assert.Equal(HttpStatusCode.Forbidden, (await Preview(_api.As(Caller.User), run.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Preview(_api.As(Caller.Anonymous), run.Id)).StatusCode);
    }

    [Fact]
    public async Task Preview_OfAnUnknownRun_IsNotFound()
    {
        var response = await Preview(Admin(), Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Preview_ListsTheNonAdjustedEntries_WhoseDefaultChangedWhileClosed()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var changed = await NewArticle(admin, seed, valuation: 4m);
        var adjusted = await NewArticle(admin, seed, valuation: 3m);
        var unchanged = await NewArticle(admin, seed, valuation: 6m);
        var run = await _api.CreateRun(location, InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, changed, 2m, 4m);
        await _api.SeedEntry(run.Id, adjusted, 1m, 2.5m);
        await MarkAdjusted(run.Id, adjusted);
        await _api.SeedEntry(run.Id, unchanged, 1m, 6m);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, run.ETag)).StatusCode);
        // The default changes while the run is closed: nothing is revalued yet.
        await _api.SetArticleValuation(changed, 5m);
        await _api.SetArticleValuation(adjusted, 7m);

        var response = await Preview(admin, run.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(changed, item.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(4m, item.GetProperty("oldValuation").GetDecimal());
        Assert.Equal(5m, item.GetProperty("newValuation").GetDecimal());
        Assert.Equal(1, item.GetProperty("entryCount").GetInt32());
    }

    [Fact]
    public async Task Preview_ShowsAChangedBuyingPrice_WhenNoValuationIsStored()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var article = await NewArticle(admin, seed, valuation: null);
        await _api.Execute("UPDATE Articles SET BuyingPrice = 3.98 WHERE Id = @id", ("@id", article));
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, article, 1m, 3.98m);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, run.ETag)).StatusCode);
        await _api.Execute("UPDATE Articles SET BuyingPrice = 4.50 WHERE Id = @id", ("@id", article));

        var body = await InventoryApi.ReadJson(await Preview(admin, run.Id));

        var item = ItemFor(body, article);
        Assert.Equal(3.98m, item.GetProperty("oldValuation").GetDecimal());
        Assert.Equal(4.50m, item.GetProperty("newValuation").GetDecimal());
        Assert.Equal(1, item.GetProperty("entryCount").GetInt32());
    }

    [Fact]
    public async Task Preview_IsEmpty_WhenNothingChanged()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var article = await NewArticle(admin, seed, valuation: 4m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, article, 1m, 4m);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, run.ETag)).StatusCode);

        var body = await InventoryApi.ReadJson(await Preview(admin, run.Id));

        Assert.Empty(body.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Preview_IsEmpty_ForAnOpenRun_AndForABookedRun()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var article = await NewArticle(admin, seed, valuation: 4m);
        var open = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        await _api.SeedEntry(open.Id, article, 1m, 4m);
        await _api.SetArticleValuation(article, 5m);
        var booked = await _api.SeedBookedRun(await NewLocation(admin), new DateOnly(2026, 3, 10), seed.VendorId);

        var openBody = await InventoryApi.ReadJson(await Preview(admin, open.Id));
        var bookedBody = await InventoryApi.ReadJson(await Preview(admin, booked));

        Assert.Empty(openBody.GetProperty("items").EnumerateArray());
        Assert.Empty(bookedBody.GetProperty("items").EnumerateArray());
    }

    // ------------------------------------------------------------------ reopen

    [Fact]
    public async Task Reopen_AppliesExactlyThePreviewedChanges_LeavesAdjustedEntriesAlone_AndWritesTheHistory()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var changed = await NewArticle(admin, seed, valuation: 4m);
        var adjusted = await NewArticle(admin, seed, valuation: 3m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, changed, 2m, 4m);
        await _api.SeedEntry(run.Id, adjusted, 1m, 2.5m);
        await MarkAdjusted(run.Id, adjusted);
        var closed = await _api.Close(admin, run.Id, run.ETag);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        await _api.SetArticleValuation(changed, 5m);
        await _api.SetArticleValuation(adjusted, 7m);

        var reopened = await _api.Reopen(admin, run.Id, closed.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        Assert.Equal("open", (await InventoryApi.ReadJson(reopened)).GetProperty("status").GetString());
        Assert.Equal([(5m, false)], await EntriesOf(run.Id, changed));
        Assert.Equal([(2.5m, true)], await EntriesOf(run.Id, adjusted));

        var history = await InventoryApi.ReadJson(await _api.History(admin, run.Id));
        var reopenedEntry = history.EnumerateArray().First();
        Assert.Equal("Reopened", reopenedEntry.GetProperty("event").GetString());
        var revalued = reopenedEntry.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "revaluedEntries");
        Assert.Equal(1, revalued.GetProperty("new").GetInt32());
    }

    [Fact]
    public async Task Reopen_WithoutChanges_RevaluesNothing_AndWritesZero()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var article = await NewArticle(admin, seed, valuation: 4m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, article, 1m, 4m);
        var closed = await _api.Close(admin, run.Id, run.ETag);

        var reopened = await _api.Reopen(admin, run.Id, closed.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        Assert.Equal([(4m, false)], await EntriesOf(run.Id, article));
        var history = await InventoryApi.ReadJson(await _api.History(admin, run.Id));
        var revalued = history.EnumerateArray().First().GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "revaluedEntries");
        Assert.Equal(0, revalued.GetProperty("new").GetInt32());
    }

    [Fact]
    public async Task Reopen_WithoutIfMatch_IsPreconditionRequired_AndChangesNothing()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var article = await NewArticle(admin, seed, valuation: 4m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, article, 1m, 4m);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, run.ETag)).StatusCode);
        await _api.SetArticleValuation(article, 5m);

        var response = await _api.Reopen(admin, run.Id, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal([(4m, false)], await EntriesOf(run.Id, article));
        Assert.Equal((byte)2, await _api.StatusOf(run.Id));
    }

    [Fact]
    public async Task Reopen_WithAStaleIfMatch_IsPreconditionFailed_AndChangesNothing()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var article = await NewArticle(admin, seed, valuation: 4m);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        await _api.SeedEntry(run.Id, article, 1m, 4m);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, run.ETag)).StatusCode);
        await _api.SetArticleValuation(article, 5m);

        // The ETag of the open run is stale now: the run was closed.
        var response = await _api.Reopen(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal([(4m, false)], await EntriesOf(run.Id, article));
        Assert.Equal((byte)2, await _api.StatusOf(run.Id));
    }
}
