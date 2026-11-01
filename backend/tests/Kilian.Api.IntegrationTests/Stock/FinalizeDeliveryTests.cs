using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Finalizing a delivery (User story 2, research R6, data-model "Validation codes"): ledger rows per location, refusals that write
/// nothing, the exactly-once rule, and the read-only state of finalized movements.
/// Refusal precedence used here: <c>incomplete</c>, then <c>noLines</c>, <c>zeroQuantity</c>, <c>articleDeleted</c>, <c>locationInactive</c>.
/// </summary>
public sealed class FinalizeDeliveryTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public FinalizeDeliveryTests(KilianFactory factory) => _api = new StockApi(factory);

    /// <summary>A saved draft: vendor, two locations, article A (2.5 shelf, 1 cellar) and article B (4 cellar).</summary>
    private sealed record Scenario(
        ArticleApi.Seed Seed,
        Guid Shelf,
        Guid Cellar,
        string NameA,
        Guid ArticleA,
        Guid ArticleB,
        Guid LineA,
        Guid LineB,
        string ArticleAETag,
        Stored Draft);

    private async Task<Scenario> SavedDraft(HttpClient admin)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var (shelf, _) = await _api.CreateLocation(admin);
        var (cellar, _) = await _api.CreateLocation(admin);
        var (articleA, etagA, nameA) = await _api.CreateArticle(admin, seed);
        var (articleB, _, _) = await _api.CreateArticle(admin, seed);
        var lineA = Guid.CreateVersion7();
        var lineB = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [shelf, cellar]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(
            seed.VendorId,
            [shelf, cellar],
            Line(lineA, articleA, (shelf, "2.5"), (cellar, "1")),
            Line(lineB, articleB, (cellar, "4"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return new Scenario(seed, shelf, cellar, nameA, articleA, articleB, lineA, lineB, etagA, new Stored(draft.Id, saved.Headers.ETag!.Tag, default));
    }

    private static async Task<JsonElement> Refusal(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Finalize_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        using var client = _api.As(caller);

        var response = await _api.Finalize(client, scenario.Draft.Id, scenario.Draft.ETag);

        Assert.Equal(expected, response.StatusCode);
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_BooksOneRowPerLineAndLocation_AndReturnsTheFinalizedMovement()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);

        var response = await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(scenario.Draft.ETag, response.Headers.ETag!.Tag);
        var body = await ArticleApi.ReadJson(response);
        Assert.Equal("finalized", body.GetProperty("status").GetString());
        Assert.Equal("Test Person", body.GetProperty("finalized").GetProperty("by").GetString());
        Assert.Equal(response.Headers.ETag.Tag, body.GetProperty("etag").GetString());

        var entries = await _api.Entries(scenario.Draft.Id);
        Assert.Equal(3, entries.Count);
        Assert.Contains((scenario.ArticleA, scenario.Shelf, 2.5m), entries);
        Assert.Contains((scenario.ArticleA, scenario.Cellar, 1m), entries);
        Assert.Contains((scenario.ArticleB, scenario.Cellar, 4m), entries);

        var history = await _api.History(admin, scenario.Draft.Id);
        Assert.Equal("Finalized", StockApi.Events(history)[0]);
        var totals = Changes(history[0]).ToDictionary(c => c.GetProperty("field").GetString()!, c => c.GetProperty("new"));
        Assert.Equal(2, totals["lineCount"].GetInt32());
        Assert.Equal(7.5m, totals["totalQuantity"].GetDecimal());
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_StockShowsInTheLookupPerLocationAndInTotal()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag)).StatusCode);

        var response = await admin.GetAsync($"{LookupUrl}?input={Uri.EscapeDataString(scenario.NameA)}&locationId={scenario.Shelf}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var match = (await ArticleApi.ReadJson(response)).GetProperty("matches")[0];
        Assert.Equal(scenario.ArticleA, match.GetProperty("id").GetGuid());
        Assert.Equal(3.5m, match.GetProperty("stockTotal").GetDecimal());
        Assert.Equal(2.5m, match.GetProperty("stockAtLocation").GetDecimal());
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutLines_IsRefusedAndWritesNothing()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (shelf, _) = await _api.CreateLocation(admin);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [shelf]));

        var body = await Refusal(await _api.Finalize(admin, draft.Id, draft.ETag), HttpStatusCode.Conflict);

        Assert.Equal("noLines", body.GetProperty("code").GetString());
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        Assert.Empty(await _api.Entries(draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutLocation_NamesTheMissingField()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, []));

        var body = await Refusal(await _api.Finalize(admin, draft.Id, draft.ETag), HttpStatusCode.Conflict);

        Assert.Equal("incomplete", body.GetProperty("code").GetString());
        Assert.Equal(["locations"], body.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutVendor_NamesTheMissingField()
    {
        using var admin = _api.Admin();
        var (shelf, _) = await _api.CreateLocation(admin);
        var draft = await _api.CreateDraft(admin, Delivery(null, [shelf]));

        var body = await Refusal(await _api.Finalize(admin, draft.Id, draft.ETag), HttpStatusCode.Conflict);

        Assert.Equal("incomplete", body.GetProperty("code").GetString());
        Assert.Equal(["vendor"], body.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_LineWithoutAPositiveCount_IsRefusedWithTheLines()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        var (empty, _, _) = await _api.CreateArticle(admin, scenario.Seed);
        var emptyLine = Guid.CreateVersion7();
        var zeroLine = Guid.CreateVersion7();
        var (zero, _, _) = await _api.CreateArticle(admin, scenario.Seed);
        var saved = await _api.Save(admin, scenario.Draft.Id, scenario.Draft.ETag, Delivery(
            scenario.Seed.VendorId,
            [scenario.Shelf, scenario.Cellar],
            Line(scenario.LineA, scenario.ArticleA, (scenario.Shelf, "2.5"), (scenario.Cellar, "1")),
            Line(scenario.LineB, scenario.ArticleB, (scenario.Cellar, "4")),
            Line(emptyLine, empty),
            Line(zeroLine, zero, (scenario.Shelf, "0"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, scenario.Draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("zeroQuantity", body.GetProperty("code").GetString());
        Assert.Equal([emptyLine, zeroLine], body.GetProperty("lineIds").EnumerateArray().Select(l => l.GetGuid()));
        Assert.Empty(await _api.Entries(scenario.Draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_AfterAnArticleWasDeleted_NamesTheLine()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        var deleted = await admin.SendAsync(Json(HttpMethod.Delete, $"{ArticlesUrl}/{scenario.ArticleA}", null, scenario.ArticleAETag));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var draft = await _api.Get(admin, scenario.Draft.Id);
        var lines = (await ArticleApi.ReadJson(draft)).GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(JsonValueKind.Null, lines[0].GetProperty("article").ValueKind);

        var body = await Refusal(await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag), HttpStatusCode.Conflict);

        Assert.Equal("articleDeleted", body.GetProperty("code").GetString());
        Assert.Equal([scenario.LineA], body.GetProperty("lineIds").EnumerateArray().Select(l => l.GetGuid()));
        Assert.Empty(await _api.Entries(scenario.Draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithAnInactiveLocation_NamesTheLocation()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        var location = await admin.GetAsync($"{LocationsUrl}/{scenario.Cellar}");
        Assert.Equal(HttpStatusCode.OK, location.StatusCode);
        var deactivated = await _api.DeactivateLocation(admin, scenario.Cellar, location.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag), HttpStatusCode.Conflict);

        Assert.Equal("locationInactive", body.GetProperty("code").GetString());
        Assert.Equal([scenario.Cellar], body.GetProperty("locationIds").EnumerateArray().Select(l => l.GetGuid()));
        Assert.Equal("draft", await _api.StatusOf(scenario.Draft.Id));
        Assert.Empty(await _api.Entries(scenario.Draft.Id));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_TwiceIsRefused_WithTheOldETagAndWithTheNewOne()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        var first = await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var stale = await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag);
        var current = await _api.Finalize(admin, scenario.Draft.Id, first.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var body = await Refusal(current, HttpStatusCode.Conflict);
        Assert.Equal("notDraft", body.GetProperty("code").GetString());
        Assert.Equal(3, (await _api.Entries(scenario.Draft.Id)).Count);
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutIfMatch_IsPreconditionRequired()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);

        var response = await admin.SendAsync(Json(HttpMethod.Post, $"{MovementsUrl}/{scenario.Draft.Id}/finalize"));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Finalized_CannotBeSavedOrDiscarded()
    {
        using var admin = _api.Admin();
        var scenario = await SavedDraft(admin);
        var finalized = await _api.Finalize(admin, scenario.Draft.Id, scenario.Draft.ETag);
        var current = finalized.Headers.ETag!.Tag;

        var saved = await _api.Save(admin, scenario.Draft.Id, current, Delivery(scenario.Seed.VendorId, [scenario.Shelf]));
        var discarded = await _api.Discard(admin, scenario.Draft.Id, current);

        Assert.Equal("notDraft", (await Refusal(saved, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        Assert.Equal("notDraft", (await Refusal(discarded, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        Assert.Equal("finalized", await _api.StatusOf(scenario.Draft.Id));
        Assert.Equal(3, (await _api.Entries(scenario.Draft.Id)).Count);
        await _api.AssertNoNegativeStock();
    }
}
