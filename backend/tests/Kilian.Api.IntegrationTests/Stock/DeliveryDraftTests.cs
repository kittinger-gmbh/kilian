using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Delivery drafts (User story 2, contracts/openapi.yaml "stock-movements", research R3, R4, R8): start, whole-document autosave with
/// server-side diff, validation codes, the 60-second coalescing of history entries, and the authorization matrix.
/// </summary>
public sealed class DeliveryDraftTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public DeliveryDraftTests(KilianFactory factory) => _api = new StockApi(factory);

    private async Task<(ArticleApi.Seed Seed, Guid Location, Stored Draft)> StartDraft(HttpClient admin)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        return (seed, location, draft);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        using var client = _api.As(caller);

        var response = await _api.Create(client, Delivery(seed.VendorId, []));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = _api.Admin();
        var (_, _, draft) = await StartDraft(admin);
        using var client = _api.As(caller);

        var response = await _api.Get(client, draft.Id);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Save_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        using var client = _api.As(caller);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed, null);

        var response = await _api.Save(client, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Create_ReturnsDraftWithPurchaseReasonNumberAndStamps()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var now = _api.Factory.Time.GetUtcNow();

        var response = await _api.Create(admin, Delivery(seed.VendorId, [location]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.NotNull(response.Headers.ETag);
        var body = await ArticleApi.ReadJson(response);
        Assert.True(body.GetProperty("number").GetInt32() > 0);
        Assert.Equal("delivery", body.GetProperty("type").GetString());
        Assert.Equal("draft", body.GetProperty("status").GetString());
        Assert.Equal(MovementReason.PurchaseId, body.GetProperty("reason").GetProperty("id").GetGuid());
        Assert.Equal("Einkauf", body.GetProperty("reason").GetProperty("name").GetString());
        Assert.Equal(seed.VendorId, body.GetProperty("vendor").GetProperty("id").GetGuid());
        Assert.Equal(location, body.GetProperty("locations")[0].GetProperty("id").GetGuid());
        Assert.Equal(now, body.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.Equal("Test Person", body.GetProperty("created").GetProperty("by").GetString());
        Assert.Equal(now, body.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(response.Headers.ETag!.Tag, body.GetProperty("etag").GetString());
    }

    [Fact]
    public async Task Create_IgnoresReasonInTheBodyForDeliveries()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var body = Delivery(seed.VendorId, [location]);
        body["reasonId"] = MovementReason.SaleId.ToString();

        var response = await _api.Create(admin, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ArticleApi.ReadJson(response);
        Assert.Equal(MovementReason.PurchaseId, created.GetProperty("reason").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Get_ReturnsLinesInPositionOrderAndTheETag()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (first, _, _, _) = await _api.CreateArticle(admin, seed);
        var (second, _, _, _) = await _api.CreateArticle(admin, seed);
        var lineA = Guid.CreateVersion7();
        var lineB = Guid.CreateVersion7();
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineA, first, (location, "2")), Line(lineB, second)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var response = await _api.Get(admin, draft.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(saved.Headers.ETag!.Tag, response.Headers.ETag!.Tag);
        var body = await ArticleApi.ReadJson(response);
        var lines = body.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal([lineA, lineB], lines.Select(l => l.GetProperty("id").GetGuid()));
        Assert.Equal(first, lines[0].GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(2m, lines[0].GetProperty("counts")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(0, lines[1].GetProperty("counts").GetArrayLength());
    }

    [Fact]
    public async Task Save_WritesTheWholeDocumentAndReturnsANewETag()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        var lineId = Guid.CreateVersion7();

        var response = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "2.5"))));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(draft.ETag, response.Headers.ETag!.Tag);
        var body = await ArticleApi.ReadJson(response);
        var line = body.GetProperty("lines")[0];
        Assert.Equal(lineId, line.GetProperty("id").GetGuid());
        Assert.Equal(2.5m, line.GetProperty("counts")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(1, await _api.LineCount(draft.Id));
    }

    [Fact]
    public async Task Save_HistoryListsOnlyTheChangedRows()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (first, _, _, _) = await _api.CreateArticle(admin, seed);
        var (second, _, _, _) = await _api.CreateArticle(admin, seed);
        var lineA = Guid.CreateVersion7();
        var firstSave = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineA, first, (location, "2"))));
        Assert.Equal(HttpStatusCode.OK, firstSave.StatusCode);
        _api.Factory.Time.Advance(TimeSpan.FromSeconds(61));

        var lineB = Guid.CreateVersion7();
        var secondSave = await _api.Save(admin, draft.Id, firstSave.Headers.ETag!.Tag, Delivery(seed.VendorId, [location], Line(lineA, first, (location, "3")), Line(lineB, second, (location, "1"))));

        Assert.Equal(HttpStatusCode.OK, secondSave.StatusCode);
        var history = await _api.History(admin, draft.Id);
        Assert.Equal(["Changed", "Changed", "Created"], StockApi.Events(history));
        var newest = Changes(history[0]);
        Assert.Equal(["line", "line"], newest.Select(c => c.GetProperty("field").GetString()));
        var changedA = newest.Single(c => c.GetProperty("new").ValueKind == JsonValueKind.Object && c.GetProperty("new").GetProperty("article").GetProperty("id").GetGuid() == first);
        Assert.Equal(2m, changedA.GetProperty("old").GetProperty("counts")[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(3m, changedA.GetProperty("new").GetProperty("counts")[0].GetProperty("quantity").GetDecimal());
        var addedB = newest.Single(c => c.GetProperty("new").ValueKind == JsonValueKind.Object && c.GetProperty("new").GetProperty("article").GetProperty("id").GetGuid() == second);
        Assert.Equal(JsonValueKind.Null, addedB.GetProperty("old").ValueKind);
    }

    [Fact]
    public async Task Created_HistoryHoldsTheHeaderFields()
    {
        using var admin = _api.Admin();
        var (_, location, draft) = await StartDraft(admin);

        var history = await _api.History(admin, draft.Id);

        Assert.Equal(["Created"], StockApi.Events(history));
        var fields = Changes(history[0]).Select(c => c.GetProperty("field").GetString()).ToArray();
        Assert.Contains("vendor", fields);
        Assert.Contains("locations", fields);
        Assert.Contains("reason", fields);
        Assert.DoesNotContain("line", fields);
        Assert.Equal(location, Changes(history[0]).Single(c => c.GetProperty("field").GetString() == "locations").GetProperty("new")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Save_TwoSavesWithinSixtySeconds_MergeIntoOneEntry()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        var lineId = Guid.CreateVersion7();
        var first = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "2"))));
        _api.Factory.Time.Advance(TimeSpan.FromSeconds(30));

        var second = await _api.Save(admin, draft.Id, first.Headers.ETag!.Tag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "3"))));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var history = await _api.History(admin, draft.Id);
        Assert.Equal(["Changed", "Created"], StockApi.Events(history));
        var merged = Changes(history[0]);
        Assert.Single(merged);
        Assert.Equal(JsonValueKind.Null, merged[0].GetProperty("old").ValueKind);
        Assert.Equal(3m, merged[0].GetProperty("new").GetProperty("counts")[0].GetProperty("quantity").GetDecimal());
    }

    [Fact]
    public async Task Save_AfterSixtySeconds_AppendsAnEntry()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        var lineId = Guid.CreateVersion7();
        var first = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "2"))));
        _api.Factory.Time.Advance(TimeSpan.FromSeconds(61));

        var second = await _api.Save(admin, draft.Id, first.Headers.ETag!.Tag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "3"))));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(["Changed", "Changed", "Created"], StockApi.Events(await _api.History(admin, draft.Id)));
    }

    [Fact]
    public async Task Save_ByAnotherUser_AppendsASeparateEntry()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        var lineId = Guid.CreateVersion7();
        var first = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "2"))));
        using var other = _api.OtherUser("22222222-aaaa-4bbb-8ccc-333333333333");

        var second = await _api.Save(other, draft.Id, first.Headers.ETag!.Tag, Delivery(seed.VendorId, [location], Line(lineId, article, (location, "3"))));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var history = await _api.History(admin, draft.Id);
        Assert.Equal(["Changed", "Changed", "Created"], StockApi.Events(history));
        Assert.Equal("Max Mustermann", history[0].GetProperty("by").GetString());
    }

    [Fact]
    public async Task Create_WithDeactivatedVendor_IsRefused()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var deactivated = await _api.SetVendorActive(admin, seed.VendorId, seed.VendorETag, false);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var response = await _api.Create(admin, Delivery(seed.VendorId, [location]));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "vendorId"));
    }

    [Fact]
    public async Task Create_WithDeactivatedLocation_IsRefused()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, etag) = await _api.CreateLocation(admin);
        var deactivated = await _api.DeactivateLocation(admin, location, etag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var response = await _api.Create(admin, Delivery(seed.VendorId, [location]));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "locationIds"));
    }

    [Fact]
    public async Task Save_KeepsAnAlreadyDeactivatedVendorWhenItIsUnchanged_ButRefusesAnotherOne()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        Assert.Equal(HttpStatusCode.OK, (await _api.SetVendorActive(admin, seed.VendorId, seed.VendorETag, false)).StatusCode);
        var other = await _api.Articles.SeedMasterData(admin);
        Assert.Equal(HttpStatusCode.OK, (await _api.SetVendorActive(admin, other.VendorId, other.VendorETag, false)).StatusCode);

        var kept = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));
        var changed = await _api.Save(admin, draft.Id, kept.Headers.ETag!.Tag, Delivery(other.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1"))));

        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(["inactive"], ArticleApi.Errors(await ArticleApi.ReadJson(changed), "vendorId"));
    }

    [Fact]
    public async Task Save_ReasonInTheBodyIsIgnoredForDeliveries()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var document = Delivery(seed.VendorId, [location]);
        document["reasonId"] = MovementReason.ReversalId.ToString();

        var response = await _api.Save(admin, draft.Id, draft.ETag, document);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(MovementReason.PurchaseId, (await ArticleApi.ReadJson(response)).GetProperty("reason").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Save_WithoutIfMatch_IsPreconditionRequired()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);

        var response = await admin.SendAsync(Json(HttpMethod.Put, $"{MovementsUrl}/{draft.Id}", Delivery(seed.VendorId, [location])));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Save_WithAStaleETag_IsPreconditionFailed()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var first = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location]));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var stale = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location]));

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task Save_BodyOver512KilobytesIsRejected()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var document = Delivery(seed.VendorId, [location]);
        document["pad"] = new string('x', 600 * 1024);

        var response = await _api.Save(admin, draft.Id, draft.ETag, document);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("0", HttpStatusCode.OK, null)]
    [InlineData("2.5", HttpStatusCode.OK, null)]
    [InlineData("-1", HttpStatusCode.BadRequest, "notPositive")]
    [InlineData("1.2345", HttpStatusCode.BadRequest, "tooManyDecimals")]
    [InlineData("100000", HttpStatusCode.BadRequest, "outOfRange")]
    public async Task Save_CountRules(string quantity, HttpStatusCode expected, string? code)
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);

        var response = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, quantity))));

        Assert.Equal(expected, response.StatusCode);
        if (code is not null)
        {
            Assert.Equal([code], ArticleApi.Errors(await ArticleApi.ReadJson(response), "lines[0].counts[0].quantity"));
        }
    }

    [Fact]
    public async Task Save_CountForALocationOfAnotherMovement_IsRefused()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        var (elsewhere, _) = await _api.CreateLocation(admin);

        var response = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (elsewhere, "1"))));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notInMovement"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "lines[0].counts[0].locationId"));
    }

    [Fact]
    public async Task Save_MoreThan500Lines_IsRefused()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var lines = Enumerable.Range(0, 501).Select(_ => Line(Guid.CreateVersion7(), Guid.CreateVersion7())).ToArray();

        var response = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], lines));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooMany"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "lines"));
    }

    [Fact]
    public async Task Save_SameArticleTwice_IsRefused()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);

        var response = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "1")), Line(Guid.NewGuid(), article, (location, "2"))));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["duplicate"], ArticleApi.Errors(await ArticleApi.ReadJson(response), "lines[1].articleId"));
    }

    [Fact]
    public async Task Save_LocationsTooManyOrTwice_AreRefused()
    {
        using var admin = _api.Admin();
        var (seed, location, draft) = await StartDraft(admin);

        var tooMany = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, Enumerable.Range(0, 11).Select(_ => Guid.CreateVersion7())));
        var twice = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location, location]));

        Assert.Equal(["tooMany"], ArticleApi.Errors(await ArticleApi.ReadJson(tooMany), "locationIds"));
        Assert.Equal(["duplicate"], ArticleApi.Errors(await ArticleApi.ReadJson(twice), "locationIds"));
    }

    [Fact]
    public async Task Discard_RemovesTheDraftAndKeepsItsHistory()
    {
        using var admin = _api.Admin();
        var (_, _, draft) = await StartDraft(admin);

        var response = await _api.Discard(admin, draft.Id, draft.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get(admin, draft.Id)).StatusCode);
        Assert.Equal(["Deleted", "Created"], StockApi.Events(await _api.History(admin, draft.Id)));
    }
}
