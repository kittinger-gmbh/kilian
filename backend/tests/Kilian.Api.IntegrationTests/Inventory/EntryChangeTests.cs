using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Changing and deleting counted entries (US4, contracts/openapi.yaml <c>updateInventoryEntry</c> and <c>deleteInventoryEntry</c>): the
/// <c>If-Match</c> preconditions of an entry (428, 412 with the current entry), the validation as on create, the adjusted flag, "Bewertung
/// merken" with its article ETag and the revaluation of the other entries, the open-run rule, and the run totals that follow a change.
/// The clock stands on <see cref="KilianFactory.FixedNow"/>.
/// </summary>
public sealed class EntryChangeTests : IClassFixture<KilianFactory>
{
    private const string RefusalHeader = "X-Kilian-Refusal";

    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public EntryChangeTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private async Task<Guid> NewLocation(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    /// <summary>An article of a fresh vendor with buying price 3.98 and one EAN; returns its id and name.</summary>
    private async Task<(Guid Id, string Name)> NewArticle(HttpClient admin)
    {
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var (id, _, name) = await _api.Stock.CreateArticle(admin, seed, null, ArticleApi.NewEan());
        return (id, name);
    }

    /// <summary>The input of an entry (<c>InventoryEntryInput</c>): count, valuation and the "Bewertung merken" request.</summary>
    private static JsonObject InputBody(string quantity, string valuation, bool? rememberValuation = null, string? articleEtag = null)
    {
        var body = new JsonObject
        {
            ["quantity"] = JsonNode.Parse(quantity),
            ["valuation"] = JsonNode.Parse(valuation),
        };
        if (rememberValuation is { } remember)
        {
            body["rememberValuation"] = remember;
        }

        if (articleEtag is not null)
        {
            body["articleEtag"] = articleEtag;
        }

        return body;
    }

    /// <summary>The body of a save (<c>InventoryEntryCreate</c>): the input with the client-created id and the article.</summary>
    private static JsonObject CreateBody(Guid id, Guid articleId, string quantity, string valuation)
    {
        var body = InputBody(quantity, valuation);
        body["id"] = id.ToString();
        body["articleId"] = articleId.ToString();
        return body;
    }

    private static string EntryUrl(Guid runId, Guid entryId) => $"{InventoryApi.RunsUrl}/{runId}/entries/{entryId}";

    private Task<HttpResponseMessage> PostEntry(HttpClient client, Guid runId, JsonObject body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{runId}/entries", body));

    private Task<HttpResponseMessage> PutEntry(HttpClient client, Guid runId, Guid entryId, string? etag, JsonObject body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Put, EntryUrl(runId, entryId), body, etag));

    private Task<HttpResponseMessage> DeleteEntry(HttpClient client, Guid runId, Guid entryId, string? etag) =>
        client.SendAsync(StockApi.Json(HttpMethod.Delete, EntryUrl(runId, entryId), null, etag));

    /// <summary>An entry as saved: its id, its ETag and the saved body.</summary>
    private sealed record Counted(Guid Id, string ETag, JsonElement Body);

    /// <summary>Saves one entry through the manual mode with the default valuation and asserts 201.</summary>
    private async Task<Counted> Count(HttpClient client, Guid runId, Guid articleId, string quantity = "2", string valuation = "3.98")
    {
        var entryId = Guid.CreateVersion7();
        var response = await PostEntry(client, runId, CreateBody(entryId, articleId, quantity, valuation));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new Counted(entryId, response.Headers.ETag!.Tag, await InventoryApi.ReadJson(response));
    }

    private async Task<string> ArticleEtag(HttpClient admin, Guid articleId)
    {
        var response = await admin.GetAsync($"{ArticleApi.Url}/{articleId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private Task<decimal> StoredQuantity(Guid entryId) =>
        _api.Stock.Scalar<decimal>("SELECT Quantity FROM InventoryEntries WHERE Id = @id", ("@id", entryId));

    private Task<decimal> StoredEntryValuation(Guid entryId) =>
        _api.Stock.Scalar<decimal>("SELECT Valuation FROM InventoryEntries WHERE Id = @id", ("@id", entryId));

    private Task<bool> StoredAdjusted(Guid entryId) =>
        _api.Stock.Scalar<bool>("SELECT IsValuationAdjusted FROM InventoryEntries WHERE Id = @id", ("@id", entryId));

    private Task<decimal> StoredArticleValuation(Guid articleId) =>
        _api.Stock.Scalar<decimal>("SELECT Valuation FROM Articles WHERE Id = @id", ("@id", articleId));

    /// <summary>The article count and the inventory value of a run, as the run's details show them.</summary>
    private async Task<(int ArticleCount, decimal InventoryValue)> Totals(HttpClient client, Guid runId)
    {
        var body = await InventoryApi.ReadJson(await _api.Get(client, runId));
        return (body.GetProperty("articleCount").GetInt32(), body.GetProperty("inventoryValue").GetDecimal());
    }

    // ------------------------------------------------------------------ update: preconditions

    [Fact]
    public async Task Update_WithoutIfMatch_IsPreconditionRequired_AndNothingChanges()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);

        var response = await PutEntry(admin, run.Id, entry.Id, null, InputBody("3", "3.98"));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(2m, await StoredQuantity(entry.Id));
    }

    [Fact]
    public async Task Update_WithAStaleIfMatch_IsPreconditionFailed_WithTheCurrentEntry()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);
        var first = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("3", "3.98"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var stale = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("5", "3.98"));

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var body = await InventoryApi.ReadJson(stale);
        Assert.Equal(entry.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(3m, body.GetProperty("quantity").GetDecimal());
        Assert.Equal(first.Headers.ETag!.Tag, stale.Headers.ETag!.Tag);
        Assert.Equal(3m, await StoredQuantity(entry.Id));
    }

    [Fact]
    public async Task Update_OfAnUnknownEntry_OrOfAnotherRun_IsNotFound_AndDeleteToo()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var first = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var second = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, first.Id, article.Id);
        var unknown = Guid.CreateVersion7();

        var unknownPut = await PutEntry(admin, first.Id, unknown, entry.ETag, InputBody("3", "3.98"));
        var foreignPut = await PutEntry(admin, second.Id, entry.Id, entry.ETag, InputBody("3", "3.98"));
        var unknownDelete = await DeleteEntry(admin, first.Id, unknown, entry.ETag);
        var foreignDelete = await DeleteEntry(admin, second.Id, entry.Id, entry.ETag);

        Assert.Equal(HttpStatusCode.NotFound, unknownPut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignPut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignDelete.StatusCode);
        Assert.Equal(2m, await StoredQuantity(entry.Id));
        Assert.Equal(1, await _api.EntryCount(first.Id));
    }

    // ------------------------------------------------------------------ update: validation and the adjusted flag

    [Theory]
    [InlineData("0", "1.00", "quantity", "notPositive")]
    [InlineData("100000", "1.00", "quantity", "outOfRange")]
    [InlineData("1.2345", "1.00", "quantity", "tooManyDecimals")]
    [InlineData("1", "-0.01", "valuation", "outOfRange")]
    [InlineData("1", "100000", "valuation", "outOfRange")]
    [InlineData("1", "1.001", "valuation", "tooManyDecimals")]
    public async Task Update_InvalidQuantityOrValuation_IsBadRequest_WithFieldCodes_AndNothingChanges(string quantity, string valuation, string field, string code)
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);

        var response = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody(quantity, valuation));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], InventoryApi.Errors(await InventoryApi.ReadJson(response), field));
        Assert.Equal(2m, await StoredQuantity(entry.Id));
    }

    [Fact]
    public async Task Update_ChangesQuantityAndValuation_WithANewEtag_TheStamps_AndTheAdjustedFlag()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);
        _factory.Time.Advance(TimeSpan.FromMinutes(5));
        var now = _factory.Time.GetUtcNow();

        var response = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("4", "1.50"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(entry.ETag, response.Headers.ETag!.Tag);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(entry.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(4m, body.GetProperty("quantity").GetDecimal());
        Assert.Equal(1.50m, body.GetProperty("valuation").GetDecimal());
        Assert.Equal(3.98m, body.GetProperty("buyingPrice").GetDecimal());
        Assert.True(body.GetProperty("isValuationAdjusted").GetBoolean());
        Assert.Equal(0, body.GetProperty("revaluedCount").GetInt32());
        Assert.Equal(response.Headers.ETag!.Tag, body.GetProperty("etag").GetString());
        Assert.Equal(entry.Body.GetProperty("created").GetProperty("at").GetDateTimeOffset(), body.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(now, body.GetProperty("lastChanged").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(4m, await StoredQuantity(entry.Id));
        Assert.Equal(1.50m, await StoredEntryValuation(entry.Id));
        Assert.True(await StoredAdjusted(entry.Id));
    }

    [Fact]
    public async Task Update_EditBackToTheDefault_ClearsIsValuationAdjusted()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id, "2", "3.98");

        var adjusted = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("2", "1.50"));
        Assert.Equal(HttpStatusCode.OK, adjusted.StatusCode);
        Assert.True(await StoredAdjusted(entry.Id));

        var back = await PutEntry(admin, run.Id, entry.Id, adjusted.Headers.ETag!.Tag, InputBody("2", "3.98"));

        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        var body = await InventoryApi.ReadJson(back);
        Assert.Equal(3.98m, body.GetProperty("valuation").GetDecimal());
        Assert.False(body.GetProperty("isValuationAdjusted").GetBoolean());
        Assert.Equal(3.98m, await StoredEntryValuation(entry.Id));
        Assert.False(await StoredAdjusted(entry.Id));
    }

    // ------------------------------------------------------------------ update: remember valuation

    [Fact]
    public async Task Update_RememberWithoutArticleEtag_IsBadRequest_Required()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);

        var response = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("3", "2.50", rememberValuation: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], InventoryApi.Errors(await InventoryApi.ReadJson(response), "articleEtag"));
        Assert.Equal(2m, await StoredQuantity(entry.Id));
    }

    [Fact]
    public async Task Update_RememberWithAStaleArticleEtag_IsPreconditionFailed_WithTheCurrentArticle_AndTheRefusalHeader()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);
        var staleEtag = await ArticleEtag(admin, article.Id);
        await _api.SetArticleValuation(article.Id, 3.50m);

        var response = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("3", "2.50", rememberValuation: true, articleEtag: staleEtag));

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("articleChanged", response.Headers.GetValues(RefusalHeader).Single());
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(article.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(3.50m, body.GetProperty("valuation").GetDecimal());
        Assert.Equal(2m, await StoredQuantity(entry.Id));
        Assert.Equal(3.98m, await StoredEntryValuation(entry.Id));
    }

    [Fact]
    public async Task Update_RememberWithTheCurrentArticleEtag_UpdatesTheArticle_AndRevaluesTheOtherEntries_NotItself()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var other = await Count(admin, run.Id, article.Id, "1", "3.98");
        var entry = await Count(admin, run.Id, article.Id, "2", "3.98");
        var etag = await ArticleEtag(admin, article.Id);

        var response = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("2", "2.50", rememberValuation: true, articleEtag: etag));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(1, body.GetProperty("revaluedCount").GetInt32());
        Assert.False(body.GetProperty("isValuationAdjusted").GetBoolean());
        Assert.Equal(2.5m, body.GetProperty("valuation").GetDecimal());
        Assert.Equal(2.5m, await StoredArticleValuation(article.Id));
        Assert.Equal(2.5m, await StoredEntryValuation(other.Id));
        Assert.Equal(2.5m, await StoredEntryValuation(entry.Id));
        Assert.False(await StoredAdjusted(entry.Id));
    }

    // ------------------------------------------------------------------ update and delete: open runs only

    [Fact]
    public async Task Update_IntoAClosedRun_IsConflict_NotOpen_ForAdmin_AndNotFound_ForUser()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var closed = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        var entry = await Count(admin, closed.Id, article.Id);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closed.Id, closed.ETag)).StatusCode);
        using var user = _api.As(Caller.User);

        var asAdmin = await PutEntry(admin, closed.Id, entry.Id, entry.ETag, InputBody("3", "3.98"));
        var asUser = await PutEntry(user, closed.Id, entry.Id, entry.ETag, InputBody("3", "3.98"));

        Assert.Equal(HttpStatusCode.Conflict, asAdmin.StatusCode);
        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(asAdmin)));
        Assert.Equal(HttpStatusCode.NotFound, asUser.StatusCode);
        Assert.Equal(2m, await StoredQuantity(entry.Id));
    }

    [Fact]
    public async Task Update_AndDelete_IntoABookedRun_AreConflict_NotOpen()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var vendorId = (await _api.Stock.Articles.SeedMasterData(admin)).VendorId;
        var runId = await _api.SeedBookedRun(await NewLocation(admin), InventoryApi.Yesterday, vendorId);
        await _api.SeedEntry(runId, article.Id, 2m, 3.98m);
        var entryId = await _api.Stock.Scalar<Guid>("SELECT Id FROM InventoryEntries WHERE RunId = @run", ("@run", runId));
        var etag = (await InventoryApi.ReadJson(await _api.ListEntries(admin, runId))).GetProperty("items").EnumerateArray().First().GetProperty("etag").GetString()!;

        var put = await PutEntry(admin, runId, entryId, etag, InputBody("3", "3.98"));
        var delete = await DeleteEntry(admin, runId, entryId, etag);

        Assert.Equal(HttpStatusCode.Conflict, put.StatusCode);
        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(put)));
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(delete)));
        Assert.Equal(2m, await StoredQuantity(entryId));
        Assert.Equal(1, await _api.EntryCount(runId));
    }

    [Fact]
    public async Task Update_AndDelete_ByAUser_ChangeAndRemoveAnyonesEntryOfAnOpenRun()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);
        using var user = _api.As(Caller.User);

        var put = await PutEntry(user, run.Id, entry.Id, entry.ETag, InputBody("3", "3.98"));
        var delete = await DeleteEntry(user, run.Id, entry.Id, put.Headers.ETag?.Tag);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    // ------------------------------------------------------------------ delete

    [Fact]
    public async Task Delete_WithoutIfMatch_IsPreconditionRequired_AndNothingChanges()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);

        var response = await DeleteEntry(admin, run.Id, entry.Id, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Delete_WithAStaleIfMatch_IsPreconditionFailed_WithTheCurrentEntry()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id);
        var changed = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("3", "3.98"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        var stale = await DeleteEntry(admin, run.Id, entry.Id, entry.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var body = await InventoryApi.ReadJson(stale);
        Assert.Equal(entry.Id, body.GetProperty("id").GetGuid());
        Assert.Equal(3m, body.GetProperty("quantity").GetDecimal());
        Assert.Equal(changed.Headers.ETag!.Tag, stale.Headers.ETag!.Tag);
        Assert.Equal(1, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task Delete_IntoAClosedRun_IsConflict_NotOpen_ForAdmin_AndNotFound_ForUser()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var closed = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        var entry = await Count(admin, closed.Id, article.Id);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closed.Id, closed.ETag)).StatusCode);
        using var user = _api.As(Caller.User);

        var asAdmin = await DeleteEntry(admin, closed.Id, entry.Id, entry.ETag);
        var asUser = await DeleteEntry(user, closed.Id, entry.Id, entry.ETag);

        Assert.Equal(HttpStatusCode.Conflict, asAdmin.StatusCode);
        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(asAdmin)));
        Assert.Equal(HttpStatusCode.NotFound, asUser.StatusCode);
        Assert.Equal(1, await _api.EntryCount(closed.Id));
    }

    // ------------------------------------------------------------------ the run totals follow

    [Fact]
    public async Task Update_AndDelete_MoveTheRunTotals()
    {
        var admin = Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var entry = await Count(admin, run.Id, article.Id, "2", "3.98");
        Assert.Equal((1, 7.96m), await Totals(admin, run.Id));

        var changed = await PutEntry(admin, run.Id, entry.Id, entry.ETag, InputBody("4", "1.50"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal((1, 6.00m), await Totals(admin, run.Id));

        var deleted = await DeleteEntry(admin, run.Id, entry.Id, changed.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await _api.EntryCount(run.Id));
        Assert.Equal((0, 0m), await Totals(admin, run.Id));
    }
}
