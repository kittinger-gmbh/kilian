using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Commission articles are not counted (feature 017, US4, FR-017, SC-004): a scan, a manual entry and an entry picked through the advanced
/// search are refused with 409 <c>commissionArticle</c> and store nothing, also for an article without a stored price (which counting used to
/// answer with 500). Evaluation and booking preview never contain them.
/// </summary>
public sealed class CommissionInventoryTests : IClassFixture<KilianFactory>
{
    private readonly InventoryApi _api;

    public CommissionInventoryTests(KilianFactory factory) => _api = new InventoryApi(factory);

    private HttpClient Admin() => _api.Admin();

    /// <summary>A commission article (in a commission subcategory) with one EAN; the selling price is stored only when asked.</summary>
    private async Task<(Guid Id, string Name, string Ean)> CommissionArticle(HttpClient admin, bool withPrice)
    {
        var seed = await _api.Stock.Articles.SeedCommissionMasterData(admin);
        var ean = ArticleApi.NewEan();
        var name = ArticleApi.UniqueName("Karten");
        var body = ArticleApi.CommissionBody(seed, name, null, withPrice ? 3.50m : null);
        body["eans"] = new JsonArray(JsonValue.Create(ean)!);
        var response = await admin.PostAsJsonAsync(ArticleApi.Url, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid(), name, ean);
    }

    /// <summary>A normal article with one EAN; returns its id and name.</summary>
    private async Task<(Guid Id, string Name, string Ean)> NormalArticle(HttpClient admin)
    {
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var (id, _, name) = await _api.Stock.CreateArticle(admin, seed, null, ean);
        return (id, name, ean);
    }

    private static JsonObject EntryBody(Guid entryId, Guid articleId) => new()
    {
        ["id"] = entryId.ToString(),
        ["articleId"] = articleId.ToString(),
        ["quantity"] = JsonNode.Parse("1"),
        ["valuation"] = JsonNode.Parse("3.50"),
    };

    private static async Task<JsonElement> Refusal(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Scan_RefusesCommissionArticle_AndStoresNothing(bool withPrice)
    {
        using var admin = Admin();
        var location = (await _api.Stock.CreateLocation(admin)).Id;
        var run = await _api.CreateRun(location, InventoryApi.Today, admin);
        var (_, _, ean) = await CommissionArticle(admin, withPrice);

        var refused = await Refusal(await _api.Scan(admin, run.Id, Guid.CreateVersion7(), ean));

        Assert.Equal("commissionArticle", InventoryApi.Code(refused));
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManualEntry_RefusesCommissionArticle_AndStoresNothing(bool withPrice)
    {
        using var admin = Admin();
        var location = (await _api.Stock.CreateLocation(admin)).Id;
        var run = await _api.CreateRun(location, InventoryApi.Today, admin);
        var (article, _, _) = await CommissionArticle(admin, withPrice);

        // The entry that the advanced search hands over is the same request as a manual one.
        var refused = await Refusal(await admin.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run.Id}/entries", EntryBody(Guid.CreateVersion7(), article))));

        Assert.Equal("commissionArticle", InventoryApi.Code(refused));
        Assert.Equal(0, await _api.EntryCount(run.Id));
    }

    [Fact]
    public async Task EvaluationAndBookingPreview_LeaveOutCommissionArticles()
    {
        using var admin = Admin();
        var location = (await _api.Stock.CreateLocation(admin)).Id;
        var run = await _api.CreateRun(location, InventoryApi.Yesterday, admin);
        var normal = await NormalArticle(admin);
        var (commission, commissionName, commissionEan) = await CommissionArticle(admin, withPrice: true);
        Assert.Equal(HttpStatusCode.Created, (await _api.Scan(admin, run.Id, Guid.CreateVersion7(), normal.Ean)).StatusCode);
        await Refusal(await _api.Scan(admin, run.Id, Guid.CreateVersion7(), commissionEan));

        var evaluation = await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{run.Id}/evaluation");
        // The booking preview is for a closed run.
        var closed = await _api.Close(admin, run.Id, await _api.ETagOf(admin, run.Id));
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var preview = await admin.GetStringAsync($"{InventoryApi.RunsUrl}/{run.Id}/booking-preview");

        Assert.Contains(normal.Name, evaluation);
        foreach (var text in new[] { evaluation, preview })
        {
            Assert.DoesNotContain(commissionName, text);
            Assert.DoesNotContain(commission.ToString(), text);
        }
    }
}
