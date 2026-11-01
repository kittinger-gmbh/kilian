using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Header locking and the vendor check (change plan C11, C12): while a draft has lines its transfer source and destination or its
/// correction reason and location cannot change (409 <c>headerLocked</c>), a delivery's lines must belong to its vendor (409
/// <c>vendorMismatch</c>, also on finalize), and removing all lines unlocks the header again.
/// </summary>
public sealed class HeaderLockTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public HeaderLockTests(KilianFactory factory) => _api = new StockApi(factory);

    private static async Task<JsonElement> Refusal(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private static JsonObject Transfer(Guid? source, Guid? destination, params JsonObject[] lines) => new()
    {
        ["type"] = "transfer",
        ["sourceLocationId"] = source?.ToString(),
        ["destinationLocationId"] = destination?.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => l.DeepClone()).ToArray()),
    };

    private static JsonObject TransferLine(Guid id, Guid article) => new()
    {
        ["id"] = id.ToString(),
        ["articleId"] = article.ToString(),
        ["quantity"] = 1,
    };

    private static JsonObject Correction(Guid? reason, params JsonObject[] lines) => new()
    {
        ["type"] = "correction",
        ["reasonId"] = reason?.ToString(),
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

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    // ---- transfer

    [Fact]
    public async Task Transfer_ChangingSourceOrDestinationWithLines_IsHeaderLocked()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (other, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var line = TransferLine(Guid.NewGuid(), article);
        var draft = await _api.CreateDraft(admin, Transfer(source, destination));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Transfer(source, destination, line));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var etag = saved.Headers.ETag!.Tag;

        var both = await Refusal(await _api.Save(admin, draft.Id, etag, Transfer(destination, source, line)));
        var sourceOnly = await Refusal(await _api.Save(admin, draft.Id, etag, Transfer(other, destination, line)));
        var destinationOnly = await Refusal(await _api.Save(admin, draft.Id, etag, Transfer(source, other, line)));

        Assert.Equal("headerLocked", both.GetProperty("code").GetString());
        Assert.Equal(["sourceLocationId", "destinationLocationId"], Strings(both.GetProperty("fields")));
        Assert.Equal(["sourceLocationId"], Strings(sourceOnly.GetProperty("fields")));
        Assert.Equal(["destinationLocationId"], Strings(destinationOnly.GetProperty("fields")));
        Assert.Equal(1, await _api.LineCount(draft.Id));
    }

    [Fact]
    public async Task Transfer_ChangingTheHeader_IsAllowedWithoutLines_AndAfterRemovingAllLines()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (other, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Transfer(source, destination));

        var withoutLines = await _api.Save(admin, draft.Id, draft.ETag, Transfer(other, destination));
        Assert.Equal(HttpStatusCode.OK, withoutLines.StatusCode);
        var withLine = await _api.Save(admin, draft.Id, withoutLines.Headers.ETag!.Tag, Transfer(other, destination, TransferLine(Guid.NewGuid(), article)));
        Assert.Equal(HttpStatusCode.OK, withLine.StatusCode);
        var emptied = await _api.Save(admin, draft.Id, withLine.Headers.ETag!.Tag, Transfer(other, destination));
        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);

        var changed = await _api.Save(admin, draft.Id, emptied.Headers.ETag!.Tag, Transfer(source, destination));

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    [Fact]
    public async Task Transfer_SavingUnchangedHeaderWithLines_IsAllowed()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (second, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Transfer(source, destination));
        var first = await _api.Save(admin, draft.Id, draft.ETag, Transfer(source, destination, TransferLine(Guid.NewGuid(), article)));

        var more = await _api.Save(admin, draft.Id, first.Headers.ETag!.Tag, Transfer(source, destination, TransferLine(Guid.NewGuid(), article), TransferLine(Guid.NewGuid(), second)));

        Assert.Equal(HttpStatusCode.OK, more.StatusCode);
    }

    // ---- correction

    [Fact]
    public async Task Correction_ChangingTheReasonWithLines_IsHeaderLocked()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var reason = await CreateReason(admin);
        var otherReason = await CreateReason(admin);
        var line = CorrectionLine(Guid.NewGuid(), article, location);
        var draft = await _api.CreateDraft(admin, Correction(reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(reason, line));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Save(admin, draft.Id, saved.Headers.ETag!.Tag, Correction(otherReason, line)));

        Assert.Equal("headerLocked", body.GetProperty("code").GetString());
        Assert.Equal(["reasonId"], Strings(body.GetProperty("fields")));
    }

    [Fact]
    public async Task Correction_ALineAtAnotherLocation_IsHeaderLocked()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (other, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var (second, _, _) = await _api.CreateArticle(admin, seed);
        var reason = await CreateReason(admin);
        var lineId = Guid.NewGuid();
        var line = CorrectionLine(lineId, article, location);
        var draft = await _api.CreateDraft(admin, Correction(reason));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Correction(reason, line));
        var etag = saved.Headers.ETag!.Tag;

        var moved = await Refusal(await _api.Save(admin, draft.Id, etag, Correction(reason, CorrectionLine(lineId, article, other))));
        var added = await Refusal(await _api.Save(admin, draft.Id, etag, Correction(reason, line, CorrectionLine(Guid.NewGuid(), second, other))));

        Assert.Equal(["locationId"], Strings(moved.GetProperty("fields")));
        Assert.Equal(["locationId"], Strings(added.GetProperty("fields")));
    }

    [Fact]
    public async Task Correction_ChangingReasonAndLocation_IsAllowedWithoutLines_AndAfterRemovingAllLines()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (other, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var reason = await CreateReason(admin);
        var otherReason = await CreateReason(admin);
        var draft = await _api.CreateDraft(admin, Correction(reason));

        var changed = await _api.Save(admin, draft.Id, draft.ETag, Correction(otherReason));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var withLine = await _api.Save(admin, draft.Id, changed.Headers.ETag!.Tag, Correction(otherReason, CorrectionLine(Guid.NewGuid(), article, location)));
        Assert.Equal(HttpStatusCode.OK, withLine.StatusCode);
        var emptied = await _api.Save(admin, draft.Id, withLine.Headers.ETag!.Tag, Correction(otherReason));
        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);

        var unlocked = await _api.Save(admin, draft.Id, emptied.Headers.ETag!.Tag, Correction(reason, CorrectionLine(Guid.NewGuid(), article, other)));

        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
    }

    [Fact]
    public async Task RevertDraft_ALineAtAnotherLocation_IsHeaderLocked_AndTheReasonIsIgnored()
    {
        using var admin = _api.Admin();
        var seed = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        var (other, _) = await _api.CreateLocation(admin);
        var (article, _, _) = await _api.CreateArticle(admin, seed);
        var delivery = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
        Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, delivery.Id, delivery.ETag)).StatusCode);
        var revert = await ArticleApi.ReadJson(await admin.PostAsync($"{MovementsUrl}/{delivery.Id}/revert", null));
        var revertLine = revert.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var revertId = revert.GetProperty("id").GetGuid();
        var etag = revert.GetProperty("etag").GetString()!;
        var reason = await CreateReason(admin);

        var body = await Refusal(await _api.Save(admin, revertId, etag, Correction(reason, CorrectionLine(revertLine, article, other))));
        var reasonOnly = await _api.Save(admin, revertId, etag, Correction(reason, CorrectionLine(revertLine, article, location)));

        Assert.Equal("headerLocked", body.GetProperty("code").GetString());
        Assert.Equal(["locationId"], Strings(body.GetProperty("fields")));
        Assert.Equal(HttpStatusCode.OK, reasonOnly.StatusCode);
    }

    // ---- delivery vendor

    private async Task<(ArticleApi.Seed Seed, ArticleApi.Seed OtherSeed, Guid Location)> TwoVendors(HttpClient admin)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var other = await _api.Articles.SeedMasterData(admin);
        var (location, _) = await _api.CreateLocation(admin);
        return (seed, other, location);
    }

    [Fact]
    public async Task Delivery_SavingAForeignArticle_IsVendorMismatch_WithTheLineIds()
    {
        using var admin = _api.Admin();
        var (seed, otherSeed, location) = await TwoVendors(admin);
        var (own, _, _) = await _api.CreateArticle(admin, seed);
        var (foreign, _, _) = await _api.CreateArticle(admin, otherSeed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var ownLine = Guid.NewGuid();
        var foreignLine = Guid.NewGuid();

        var body = await Refusal(await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(ownLine, own, (location, "1")), Line(foreignLine, foreign, (location, "1")))));

        Assert.Equal("vendorMismatch", body.GetProperty("code").GetString());
        Assert.Equal([foreignLine.ToString()], Strings(body.GetProperty("lineIds")));
        Assert.Equal(0, await _api.LineCount(draft.Id));
    }

    [Fact]
    public async Task Delivery_ChangingTheVendorWithLines_IsVendorMismatch()
    {
        using var admin = _api.Admin();
        var (seed, otherSeed, location) = await TwoVendors(admin);
        var (own, _, _) = await _api.CreateArticle(admin, seed);
        var lineId = Guid.NewGuid();
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(lineId, own, (location, "1"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Save(admin, draft.Id, saved.Headers.ETag!.Tag, Delivery(otherSeed.VendorId, [location], Line(lineId, own, (location, "1")))));

        Assert.Equal("vendorMismatch", body.GetProperty("code").GetString());
        Assert.Single(body.GetProperty("lineIds").EnumerateArray());
    }

    [Fact]
    public async Task Delivery_ChangingTheVendor_IsAllowedAfterRemovingAllLines()
    {
        using var admin = _api.Admin();
        var (seed, otherSeed, location) = await TwoVendors(admin);
        var (own, _, _) = await _api.CreateArticle(admin, seed);
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), own, (location, "1"))));

        var emptied = await _api.Save(admin, draft.Id, saved.Headers.ETag!.Tag, Delivery(otherSeed.VendorId, [location]));

        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);
    }

    [Fact]
    public async Task Delivery_Finalize_AfterTheArticleChangedVendor_IsVendorMismatchAndWritesNothing()
    {
        using var admin = _api.Admin();
        var (seed, otherSeed, location) = await TwoVendors(admin);
        var (own, _, _) = await _api.CreateArticle(admin, seed);
        var line = Guid.NewGuid();
        var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location]));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Delivery(seed.VendorId, [location], Line(line, own, (location, "2"))));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await _api.Scalar<int>("UPDATE Articles SET VendorId = @vendor WHERE Id = @id; SELECT 1", ("@vendor", otherSeed.VendorId), ("@id", own));

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag));

        Assert.Equal("vendorMismatch", body.GetProperty("code").GetString());
        Assert.Equal([line.ToString()], Strings(body.GetProperty("lineIds")));
        Assert.Equal("draft", await _api.StatusOf(draft.Id));
        Assert.Empty(await _api.Entries(draft.Id));
    }
}
