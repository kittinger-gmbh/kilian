using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// The references of inventory runs (User story 6, data-model "Validation codes" and the edge cases of spec.md): an article with count
/// entries in a run cannot be deleted (409 <c>hasInventoryEntries</c> with the number of entries, the same shape as the other article
/// refusals; the foreign key of <c>InventoryEntries.ArticleId</c> is the backstop); a run of a location deactivated later can still be
/// closed and booked; a deactivated location cannot be chosen for a new run (<c>inactive</c>).
/// </summary>
public sealed class InventoryReferenceTests : IClassFixture<KilianFactory>
{
    private readonly InventoryApi _api;

    public InventoryReferenceTests(KilianFactory factory) => _api = new InventoryApi(factory);

    private static Task<HttpResponseMessage> DeleteArticle(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Json(HttpMethod.Delete, $"{ArticlesUrl}/{id}", null, ifMatch));

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<(Guid Id, string Ean, string ETag)> NewArticle(HttpClient admin)
    {
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var (id, etag, _) = await _api.Stock.CreateArticle(admin, seed, null, ean);
        return (id, ean, etag);
    }

    [Fact]
    public async Task ArticleWithInventoryEntries_Is409HasInventoryEntries_WithTheCount_AndNothingChanges()
    {
        var admin = _api.Admin();
        var article = await NewArticle(admin);
        var open = await _api.CreateRun((await _api.Stock.CreateLocation(admin)).Id, InventoryApi.Today, admin);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, open.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, open.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);

        var response = await DeleteArticle(admin, article.Id, article.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasInventoryEntries", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM Articles WHERE Id = @id", ("@id", article.Id)));
        Assert.Equal(2, await _api.EntryCount(open.Id));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{ArticlesUrl}/{article.Id}")).StatusCode);
    }

    [Fact]
    public async Task ArticleWithAnEntryInAClosedRun_IsStillRefused()
    {
        var admin = _api.Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun((await _api.Stock.CreateLocation(admin)).Id, InventoryApi.Yesterday, admin);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, run.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, await _api.ETagOf(admin, run.Id))).StatusCode);

        var response = await DeleteArticle(admin, article.Id, article.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("hasInventoryEntries", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ArticleWhoseEntriesAreGone_CanBeDeleted()
    {
        var admin = _api.Admin();
        var article = await NewArticle(admin);
        var run = await _api.CreateRun((await _api.Stock.CreateLocation(admin)).Id, InventoryApi.Today, admin);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, run.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);
        Assert.Equal(1, await _api.DeleteEntries(run.Id));

        var response = await DeleteArticle(admin, article.Id, article.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM Articles WHERE Id = @id", ("@id", article.Id)));
    }

    [Fact]
    public async Task RunOfALocationDeactivatedLater_CanBeClosedAndBooked()
    {
        var admin = _api.Admin();
        var article = await NewArticle(admin);
        var location = await _api.Stock.CreateLocation(admin);
        var run = await _api.CreateRun(location.Id, InventoryApi.Yesterday, admin);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, run.Id, Guid.CreateVersion7(), article.Ean)).StatusCode);

        var deactivated = await _api.Stock.DeactivateLocation(admin, location.Id, location.ETag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var closing = await _api.Close(admin, run.Id, await _api.ETagOf(admin, run.Id));
        Assert.Equal(HttpStatusCode.OK, closing.StatusCode);
        var closedETag = closing.Headers.ETag!.Tag;
        var preview = await ReadJson(await admin.GetAsync($"{InventoryApi.RunsUrl}/{run.Id}/booking-preview"));
        Assert.Equal(1, preview.GetProperty("articleCount").GetInt32());

        var body = new JsonObject
        {
            ["expectedArticleCount"] = JsonValue.Create(preview.GetProperty("articleCount").GetInt32()),
            ["expectedValueChange"] = JsonValue.Create(preview.GetProperty("valueChange").GetDecimal()),
        };
        var booking = await admin.SendAsync(Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run.Id}/book", body, closedETag));

        Assert.Equal(HttpStatusCode.OK, booking.StatusCode);
        Assert.Equal(3, await _api.StatusOf(run.Id));
    }

    [Fact]
    public async Task DeactivatedLocation_CannotBeChosenForANewRun_IsInactive()
    {
        var admin = _api.Admin();
        var location = await _api.Stock.CreateLocation(admin);
        Assert.Equal(HttpStatusCode.OK, (await _api.Stock.DeactivateLocation(admin, location.Id, location.ETag)).StatusCode);

        var response = await _api.Create(admin, InventoryApi.Input(location.Id, InventoryApi.Today));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], InventoryApi.Errors(await ReadJson(response), "locationId"));
    }
}
