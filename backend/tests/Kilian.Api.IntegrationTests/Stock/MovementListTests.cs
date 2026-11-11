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
/// The movement list (User story 7, research R11): the open drafts and one page of finalized movements in one response, the
/// per-type columns (sources, destinations, total), the filters that apply to both sections, invalid query values, and the open count
/// of the start tile. Each test uses its own location and filters by it, so the shared database does not disturb the answers.
/// </summary>
public sealed class MovementListTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public MovementListTests(KilianFactory factory) => _api = new StockApi(factory);

    private static JsonObject Transfer(Guid from, Guid to, params JsonObject[] lines) => new()
    {
        ["type"] = "transfer",
        ["sourceLocationId"] = from.ToString(),
        ["destinationLocationId"] = to.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    private static JsonObject TransferLine(Guid id, Guid article, string quantity) => new()
    {
        ["id"] = id.ToString(),
        ["articleId"] = article.ToString(),
        ["quantity"] = JsonNode.Parse(quantity),
    };

    private static JsonObject Correction(Guid reason, params JsonObject[] lines) => new()
    {
        ["type"] = "correction",
        ["reasonId"] = reason.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    private static JsonObject CorrectionLine(Guid id, Guid article, Guid location, string change) => new()
    {
        ["id"] = id.ToString(),
        ["articleId"] = article.ToString(),
        ["locationId"] = location.ToString(),
        ["quantity"] = JsonNode.Parse(change),
        ["enteredAs"] = "change",
    };

    private async Task<JsonElement> List(HttpClient client, string query)
    {
        var response = await client.GetAsync($"{MovementsUrl}?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private static JsonElement Find(JsonElement section, Guid id) =>
        section.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id);

    private static Guid[] Ids(JsonElement section) => section.EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToArray();

    private static string[] Names(JsonElement locations) => locations.EnumerateArray().Select(l => l.GetProperty("name").GetString()!).ToArray();

    /// <summary>A delivery draft of one article into one location, finalized at once; returns the movement id and its ETag.</summary>
    private async Task<(Guid Id, string ETag)> FinalizedDelivery(HttpClient admin, Guid vendor, Guid location, Guid article, string quantity)
    {
        var draft = await _api.CreateDraft(admin, Delivery(vendor, [location], Line(Guid.NewGuid(), article, (location, quantity))));
        var response = await _api.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (draft.Id, response.Headers.ETag!.Tag);
    }

    private async Task<Guid> Reason(HttpClient admin)
    {
        var response = await admin.PostAsJsonAsync("/api/movement-reasons", new { name = UniqueName("Bruch") });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task OpenDraftsAndFinalizedMovements_AreTheTwoSections()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "2"))));
        var (finalizedId, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "3");

        var list = await List(admin, $"toLocationId={location}");

        var open = Find(list.GetProperty("open"), draft.Id);
        Assert.Equal("delivery", open.GetProperty("type").GetString());
        Assert.Equal("draft", open.GetProperty("status").GetString());
        Assert.False(open.TryGetProperty("number", out _));
        Assert.Equal(open.GetProperty("date").GetDateTimeOffset(), open.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(2m, open.GetProperty("totalQuantity").GetDecimal());
        Assert.False(open.TryGetProperty("createdBy", out _));
        Assert.False(open.TryGetProperty("lastChangedBy", out _));
        Assert.Equal(seed.VendorId, open.GetProperty("vendor").GetProperty("id").GetGuid());
        Assert.Equal([location], Ids(open.GetProperty("destinations")));

        var finalized = list.GetProperty("finalized");
        var done = Find(finalized.GetProperty("items"), finalizedId);
        Assert.Equal("finalized", done.GetProperty("status").GetString());
        Assert.False(done.TryGetProperty("number", out _));
        Assert.True(done.GetProperty("createdAt").GetDateTimeOffset() <= done.GetProperty("date").GetDateTimeOffset());
        Assert.Equal(3m, done.GetProperty("totalQuantity").GetDecimal());
        Assert.Equal("Einkauf", done.GetProperty("reason").GetProperty("name").GetString());
        Assert.False(done.TryGetProperty("createdBy", out _));
        Assert.False(done.TryGetProperty("lastChangedBy", out _));
        Assert.Equal(1, finalized.GetProperty("page").GetInt32());
        Assert.Equal(50, finalized.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, finalized.GetProperty("matchCount").GetInt32());
        Assert.Equal(1, finalized.GetProperty("pageCount").GetInt32());
    }

    [Fact]
    public async Task OpenSection_IsNewestCreatedFirst_AndShowsTheCreationDate()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var first = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));
        _api.Factory.Time.Advance(TimeSpan.FromMinutes(2));
        var second = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));
        _api.Factory.Time.Advance(TimeSpan.FromMinutes(5));
        var saved = await _api.Save(admin, first.Id, first.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var list = await List(admin, $"toLocationId={location}&status=open");

        Assert.Equal([second.Id, first.Id], Ids(list.GetProperty("open")));
        var created = Find(list.GetProperty("open"), first.Id).GetProperty("date").GetDateTimeOffset();
        var changedLater = Find(list.GetProperty("open"), second.Id).GetProperty("date").GetDateTimeOffset();
        Assert.Equal(TimeSpan.FromMinutes(2), changedLater - created);
    }

    [Fact]
    public async Task FinalizedSection_ShowsTheFinalizationDate_NewestFirst()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (older, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "1");
        _api.Factory.Time.Advance(TimeSpan.FromHours(1));
        var (newer, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "1");

        var list = await List(admin, $"toLocationId={location}&status=finalized");

        var items = list.GetProperty("finalized").GetProperty("items");
        Assert.Equal([newer, older], Ids(items));
        Assert.Equal(TimeSpan.FromHours(1), Find(items, newer).GetProperty("date").GetDateTimeOffset() - Find(items, older).GetProperty("date").GetDateTimeOffset());
    }

    [Fact]
    public async Task MovementsOfTheSameInstant_KeepAStableOrder_ByIdAsTieBreaker()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        // The fake clock does not move: all of these share one creation time, and the finalized ones one finalization time.
        var drafts = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            drafts.Add((await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))))).Id);
        }

        var finalized = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            finalized.Add((await FinalizedDelivery(admin, seed.VendorId, location, article, "1")).Id);
        }

        var first = await List(admin, $"toLocationId={location}");
        var again = await List(admin, $"toLocationId={location}");

        Assert.Equal(drafts.Order(), Ids(first.GetProperty("open")).Order());
        Assert.Equal(finalized.Order(), Ids(first.GetProperty("finalized").GetProperty("items")).Order());
        Assert.Equal(Ids(first.GetProperty("open")), Ids(again.GetProperty("open")));
        Assert.Equal(Ids(first.GetProperty("finalized").GetProperty("items")), Ids(again.GetProperty("finalized").GetProperty("items")));
    }

    [Fact]
    public async Task FromAndToFilters_FollowTheSourcesAndDestinationsOfEachType()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (a, _) = await _api.CreateLocation(admin);
        var (b, _) = await _api.CreateLocation(admin);
        var (c, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (article2, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, a, 10m);
        await _api.InsertFinalizedDelivery(seed.VendorId, article2, a, 10m);
        var (delivery, _) = await FinalizedDelivery(admin, seed.VendorId, a, article, "1");
        var transfer = await _api.CreateDraft(admin, Transfer(a, b, TransferLine(Guid.NewGuid(), article, "3")));
        var reason = await Reason(admin);
        // Loses at a, gains at c.
        var correction = await _api.CreateDraft(admin, Correction(reason, CorrectionLine(Guid.NewGuid(), article, c, "2"), CorrectionLine(Guid.NewGuid(), article2, a, "-1")));

        async Task<Guid[]> All(string query)
        {
            var list = await List(admin, query);
            return Ids(list.GetProperty("open")).Concat(Ids(list.GetProperty("finalized").GetProperty("items"))).ToArray();
        }

        Assert.Equal([delivery], await All($"toLocationId={a}"));
        Assert.Equal([transfer.Id], await All($"toLocationId={b}"));
        Assert.Equal([correction.Id], await All($"toLocationId={c}"));
        Assert.Equal(new[] { transfer.Id, correction.Id }.Order(), (await All($"fromLocationId={a}")).Order());
        Assert.Empty(await All($"fromLocationId={b}"));
        Assert.Empty(await All($"fromLocationId={c}"));
        Assert.Contains(delivery, await All($"fromVendorId={seed.VendorId}"));
        Assert.DoesNotContain(transfer.Id, await All($"fromVendorId={seed.VendorId}"));
        Assert.Equal([transfer.Id], await All($"fromLocationId={a}&toLocationId={b}"));
        Assert.Empty(await All($"fromVendorId={seed.VendorId}&toLocationId={b}"));
    }

    [Fact]
    public async Task LocationFilters_OnFinalizedMovements_CoverAllTypesAndMixedSignCorrections()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (a, _) = await _api.CreateLocation(admin);
        var (b, _) = await _api.CreateLocation(admin);
        var (c, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (article2, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, a, 10m);
        await _api.InsertFinalizedDelivery(seed.VendorId, article2, a, 10m);
        var (delivery, _) = await FinalizedDelivery(admin, seed.VendorId, a, article, "1");
        var transfer = await _api.CreateDraft(admin, Transfer(a, b, TransferLine(Guid.NewGuid(), article, "3")));
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, transfer.Id, transfer.ETag)).StatusCode);
        var reason = await Reason(admin);
        // Loses article2 at a and gains article at a (mixed signs at one location), gains at c.
        var mixed = await _api.CreateDraft(admin, Correction(
            reason,
            CorrectionLine(Guid.NewGuid(), article2, a, "-1"),
            CorrectionLine(Guid.NewGuid(), article, a, "2"),
            CorrectionLine(Guid.NewGuid(), article, c, "4")));
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, mixed.Id, mixed.ETag)).StatusCode);

        async Task<Guid[]> Finalized(string query) => Ids((await List(admin, $"status=finalized&{query}")).GetProperty("finalized").GetProperty("items"));

        Assert.Equal(new[] { delivery, mixed.Id }.Order(), (await Finalized($"toLocationId={a}")).Order());
        Assert.Equal(new[] { transfer.Id, mixed.Id }.Order(), (await Finalized($"fromLocationId={a}")).Order());
        Assert.Equal([transfer.Id], await Finalized($"toLocationId={b}"));
        Assert.Equal([mixed.Id], await Finalized($"toLocationId={c}"));
        Assert.Empty(await Finalized($"fromLocationId={c}"));
        Assert.Empty(await Finalized($"fromLocationId={b}"));
        Assert.Equal([mixed.Id], await Finalized($"fromLocationId={a}&toLocationId={c}"));
        Assert.Equal([mixed.Id], await Finalized($"fromLocationId={a}&toLocationId={a}&type=correction"));
    }

    [Fact]
    public async Task Pagination_PagesAreDisjointAndInDescendingOrder()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        for (var i = 0; i < 53; i++)
        {
            _api.Factory.Time.Advance(TimeSpan.FromSeconds(1));
            await FinalizedDelivery(admin, seed.VendorId, location, article, "1");
        }

        var first = (await List(admin, $"toLocationId={location}&page=1")).GetProperty("finalized").GetProperty("items");
        var second = (await List(admin, $"toLocationId={location}&page=2")).GetProperty("finalized").GetProperty("items");

        var dates = first.EnumerateArray().Concat(second.EnumerateArray()).Select(i => i.GetProperty("date").GetDateTimeOffset()).ToArray();
        Assert.Equal(53, dates.Length);
        Assert.Equal(53, Ids(first).Concat(Ids(second)).Distinct().Count());
        Assert.Equal(dates.OrderByDescending(d => d), dates);
    }

    [Fact]
    public async Task Status_SelectsTheSection()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));
        var (finalizedId, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "1");

        var open = await List(admin, $"toLocationId={location}&status=open");
        var finalized = await List(admin, $"toLocationId={location}&status=finalized");

        Assert.Equal(1, open.GetProperty("open").GetArrayLength());
        Assert.Equal(0, open.GetProperty("finalized").GetProperty("items").GetArrayLength());
        Assert.Equal(0, finalized.GetProperty("open").GetArrayLength());
        Assert.Equal([finalizedId], Ids(finalized.GetProperty("finalized").GetProperty("items")));
    }

    [Fact]
    public async Task Transfer_ListsSourceAndDestinationAndTheTotal()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, source, 10m);
        var draft = await _api.CreateDraft(admin, Transfer(source, destination, TransferLine(Guid.NewGuid(), article, "3")));
        var finalize = await _api.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, finalize.StatusCode);

        var list = await List(admin, $"toLocationId={destination}&type=transfer");

        var item = Find(list.GetProperty("finalized").GetProperty("items"), draft.Id);
        Assert.Equal([source], Ids(item.GetProperty("sources")));
        Assert.Equal([destination], Ids(item.GetProperty("destinations")));
        Assert.Equal(3m, item.GetProperty("totalQuantity").GetDecimal());
        Assert.False(item.TryGetProperty("vendor", out _));
    }

    [Fact]
    public async Task Correction_TotalSumsTheAbsoluteChangesAndSplitsSourcesAndDestinations()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (gain, _) = await _api.CreateLocation(admin);
        var (loss, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (article2, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, loss, 10m);
        await _api.InsertFinalizedDelivery(seed.VendorId, article2, loss, 10m);
        var reason = await Reason(admin);
        var draft = await _api.CreateDraft(admin, Correction(reason, CorrectionLine(Guid.NewGuid(), article, gain, "2"), CorrectionLine(Guid.NewGuid(), article2, loss, "-5")));
        var finalize = await _api.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, finalize.StatusCode);

        var list = await List(admin, $"toLocationId={gain}&type=correction&reasonId={reason}");

        var item = Find(list.GetProperty("finalized").GetProperty("items"), draft.Id);
        Assert.Equal(7m, item.GetProperty("totalQuantity").GetDecimal());
        Assert.Equal([loss], Ids(item.GetProperty("sources")));
        Assert.Equal([gain], Ids(item.GetProperty("destinations")));
        Assert.Equal(reason, item.GetProperty("reason").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Filters_ApplyToBothSections()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (other, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));
        var (finalizedId, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "1");
        var (elsewhere, _) = await FinalizedDelivery(admin, seed.VendorId, other, article, "1");

        var byLocation = await List(admin, $"toLocationId={location}");
        var byVendor = await List(admin, $"fromVendorId={seed.VendorId}&toLocationId={location}");
        var byReason = await List(admin, $"reasonId={MovementReason.PurchaseId}&toLocationId={location}");
        var byOtherReason = await List(admin, $"reasonId={MovementReason.TransferId}&toLocationId={location}");
        var byType = await List(admin, $"type=transfer&toLocationId={location}");

        Assert.Equal([draft.Id], Ids(byLocation.GetProperty("open")));
        Assert.Equal([finalizedId], Ids(byLocation.GetProperty("finalized").GetProperty("items")));
        Assert.Equal([draft.Id], Ids(byVendor.GetProperty("open")));
        Assert.Equal([finalizedId], Ids(byVendor.GetProperty("finalized").GetProperty("items")));
        Assert.Equal([draft.Id], Ids(byReason.GetProperty("open")));
        Assert.Equal([finalizedId], Ids(byReason.GetProperty("finalized").GetProperty("items")));
        Assert.Empty(Ids(byOtherReason.GetProperty("open")));
        Assert.Equal(0, byOtherReason.GetProperty("finalized").GetProperty("matchCount").GetInt32());
        Assert.Empty(Ids(byType.GetProperty("open")));
        Assert.DoesNotContain(elsewhere, Ids(byLocation.GetProperty("finalized").GetProperty("items")));
    }

    [Fact]
    public async Task RevertedMovement_ShowsItsRevert()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (original, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "2");
        var revert = await admin.PostAsync($"{MovementsUrl}/{original}/revert", null);
        Assert.Equal(HttpStatusCode.Created, revert.StatusCode);
        var revertId = (await ArticleApi.ReadJson(revert)).GetProperty("id").GetGuid();

        var list = await List(admin, $"toLocationId={location}");
        var stornoList = await List(admin, $"fromLocationId={location}");

        var item = Find(list.GetProperty("finalized").GetProperty("items"), original);
        Assert.Equal(revertId, item.GetProperty("revertedBy").GetProperty("id").GetGuid());
        Assert.Equal("draft", item.GetProperty("revertedBy").GetProperty("status").GetString());
        Assert.Equal("correction", item.GetProperty("revertedBy").GetProperty("type").GetString());
        Assert.Equal(Find(stornoList.GetProperty("open"), revertId).GetProperty("createdAt").GetDateTimeOffset(), item.GetProperty("revertedBy").GetProperty("createdAt").GetDateTimeOffset());
        Assert.False(item.GetProperty("revertedBy").TryGetProperty("number", out _));
        var storno = Find(stornoList.GetProperty("open"), revertId);
        Assert.False(storno.TryGetProperty("revertedBy", out _));
        Assert.Equal("Storno", storno.GetProperty("reason").GetProperty("name").GetString());
    }

    [Fact]
    public async Task LocationsOfADelivery_AreListedByName()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var name = UniqueName("Regal");
        var (location, _) = await _api.CreateLocation(admin, name);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (finalizedId, _) = await FinalizedDelivery(admin, seed.VendorId, location, article, "1");

        var list = await List(admin, $"toLocationId={location}&status=finalized");

        var item = Find(list.GetProperty("finalized").GetProperty("items"), finalizedId);
        Assert.Equal([name], Names(item.GetProperty("destinations")));
    }

    [Theory]
    [InlineData("status=bogus")]
    [InlineData("type=bogus")]
    [InlineData("reasonId=nope")]
    [InlineData("fromLocationId=nope")]
    [InlineData("fromVendorId=nope")]
    [InlineData("toLocationId=nope")]
    [InlineData("fromLocationId=7c9e6679-7425-40de-944b-e07fc1f90ae7&fromVendorId=7c9e6679-7425-40de-944b-e07fc1f90ae7")]
    [InlineData("page=0")]
    [InlineData("page=abc")]
    public async Task InvalidValues_AreBadRequest(string query)
    {
        using var admin = _api.Admin();

        var response = await admin.GetAsync($"{MovementsUrl}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Pagination_FiftyPerPageAndAPageBeyondTheLastReturnsTheLast()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        for (var i = 0; i < 51; i++)
        {
            await FinalizedDelivery(admin, seed.VendorId, location, article, "1");
        }

        var first = await List(admin, $"toLocationId={location}&page=1");
        var second = await List(admin, $"toLocationId={location}&page=2");
        var beyond = await List(admin, $"toLocationId={location}&page=99");

        var finalized = first.GetProperty("finalized");
        Assert.Equal(50, finalized.GetProperty("items").GetArrayLength());
        Assert.Equal(51, finalized.GetProperty("matchCount").GetInt32());
        Assert.Equal(2, finalized.GetProperty("pageCount").GetInt32());
        Assert.Equal(1, second.GetProperty("finalized").GetProperty("items").GetArrayLength());
        Assert.Equal(2, second.GetProperty("finalized").GetProperty("page").GetInt32());
        Assert.Equal(2, beyond.GetProperty("finalized").GetProperty("page").GetInt32());
        Assert.Equal(1, beyond.GetProperty("finalized").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task OpenCount_CountsTheDrafts()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var before = await OpenCount(admin);

        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));
        var withDraft = await OpenCount(admin);
        var discarded = await _api.Discard(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.NoContent, discarded.StatusCode);
        var afterDiscard = await OpenCount(admin);

        Assert.Equal(before + 1, withDraft);
        Assert.Equal(before, afterDiscard);
    }

    private async Task<int> OpenCount(HttpClient client)
    {
        var response = await client.GetAsync($"{MovementsUrl}/open-count");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("count").GetInt32();
    }
}
