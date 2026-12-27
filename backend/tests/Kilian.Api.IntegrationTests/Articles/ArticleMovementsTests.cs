using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.MovementReasons;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// The movements of an article (change plan C8, contracts/openapi.yaml <c>listArticleStockMovements</c>): finalized ledger rows, one per
/// movement and location with the summed change, newest finalization first, pages of 50, permission <c>stockMovements.view</c>; and
/// the refusal to deactivate an article with stock (C10, <c>hasStock</c>), also against a concurrent finalize. A commission article
/// (feature 017) has no ledger rows: its rows are its sales and cancellations, with <c>count</c> and <c>change</c> 0.
/// </summary>
public sealed class ArticleMovementsTests : IClassFixture<KilianFactory>
{
    private const int Rounds = 6;

    private readonly StockApi _stock;

    public ArticleMovementsTests(KilianFactory factory)
    {
        _stock = new StockApi(factory);
        _ = factory.CreateClient();
    }

    private static string MovementsOf(Guid id, string query = "") => $"{ArticleApi.Url}/{id}/stock-movements{query}";

    private async Task<(ArticleApi.Seed Seed, Guid Article, string ETag)> OneArticle(HttpClient admin)
    {
        var seed = await _stock.Articles.SeedMasterData(admin);
        var (id, etag, _) = await _stock.CreateArticle(admin, seed, UniqueName("Kerze"));
        return (seed, id, etag);
    }

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, bool isActive, string etag) =>
        client.SendAsync(Json(HttpMethod.Put, $"{ArticleApi.Url}/{id}/active", new System.Text.Json.Nodes.JsonObject { ["isActive"] = isActive }, etag));

    private async Task InsertEntry(Guid movementId, Guid articleId, Guid locationId, decimal delta)
    {
        await using var connection = new SqlConnection(_stock.Factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta) VALUES (@movement, @article, @location, @delta)";
        command.Parameters.AddWithValue("@movement", movementId);
        command.Parameters.AddWithValue("@article", articleId);
        command.Parameters.AddWithValue("@location", locationId);
        command.Parameters.AddWithValue("@delta", delta);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task List_ShowsFinalizedRows_NewestFirst_WithReasonLocationAndSignedChange()
    {
        using var admin = _stock.Admin();
        var (seed, article, _) = await OneArticle(admin);
        var (alpha, _) = await _stock.CreateLocation(admin, $"Alpha {Guid.NewGuid():N}");
        var (beta, _) = await _stock.CreateLocation(admin, $"Beta {Guid.NewGuid():N}");
        var first = await _stock.InsertFinalizedDelivery(seed.VendorId, article, alpha, 5m);
        var second = await _stock.InsertFinalizedDelivery(seed.VendorId, article, beta, 2.5m);
        var third = await _stock.InsertFinalizedDelivery(seed.VendorId, article, alpha, -1m);

        var response = await admin.GetAsync(MovementsOf(article));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ArticleApi.ReadJson(response);
        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([third, second, first], items.Select(i => i.GetProperty("movement").GetProperty("id").GetGuid()));
        Assert.Equal([-1m, 2.5m, 5m], items.Select(i => i.GetProperty("change").GetDecimal()));
        Assert.Equal([alpha, beta, alpha], items.Select(i => i.GetProperty("location").GetProperty("id").GetGuid()));
        Assert.All(items, i => Assert.Equal(MovementReason.PurchaseId, i.GetProperty("reason").GetProperty("id").GetGuid()));
        var movement = items[2].GetProperty("movement");
        Assert.Equal("delivery", movement.GetProperty("type").GetString());
        Assert.Equal("finalized", movement.GetProperty("status").GetString());
        Assert.False(movement.TryGetProperty("number", out _));
        Assert.True(movement.TryGetProperty("createdAt", out _));
        Assert.True(items[2].TryGetProperty("finalizedAt", out _));
        Assert.True(items[2].GetProperty("location").GetProperty("isActive").GetBoolean());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(50, page.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, page.GetProperty("pageCount").GetInt32());
        Assert.Equal(3, page.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task List_SumsTheRowsOfOneMovementAndLocation_AndIgnoresOtherArticlesAndDrafts()
    {
        using var admin = _stock.Admin();
        var (seed, article, _) = await OneArticle(admin);
        var (other, _, _) = await _stock.CreateArticle(admin, seed, UniqueName("Andere"));
        var (location, _) = await _stock.CreateLocation(admin);
        var movement = await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, 4m);
        await InsertEntry(movement, article, location, -1.5m);
        await InsertEntry(movement, other, location, 9m);
        await _stock.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "7"))));

        var page = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article)));

        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(2.5m, row.GetProperty("change").GetDecimal());
        Assert.Equal(1, page.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task List_OfACommissionArticle_ShowsItsSalesAndCancellations_WithCountAndNoChange()
    {
        var sales = new SaleApi(_stock.Factory);
        var register = await SaleApi.SeedRegisterAsync(_stock.Factory);
        var article = await SaleApi.SeedCommissionArticleAsync(_stock.Factory);
        var first = await sales.SellAsync(register.RegisterId, SaleApi.Line(article, 1m, 3m), SaleApi.Line(article, 2m, 4m));
        await sales.CancelAsync(register.RegisterId, first);
        // A sale and a return in one basket: the movement keeps its line with 0.
        await sales.SellAsync(register.RegisterId, SaleApi.Line(article, 1m, 3m), SaleApi.Line(article, -1m, 3m));
        using var admin = _stock.Admin();

        var page = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article)));

        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, page.GetProperty("matchCount").GetInt32());
        Assert.Equal([0m, -3m, 3m], items.Select(i => i.GetProperty("count").GetDecimal()));
        Assert.All(items, i => Assert.Equal(0m, i.GetProperty("change").GetDecimal()));
        Assert.Equal(
            [MovementReason.SaleId, MovementReason.ReversalId, MovementReason.SaleId],
            items.Select(i => i.GetProperty("reason").GetProperty("id").GetGuid()));
        Assert.All(items, i => Assert.Equal(register.LocationId, i.GetProperty("location").GetProperty("id").GetGuid()));
        Assert.All(items, i => Assert.Equal("sale", i.GetProperty("movement").GetProperty("type").GetString()));
        Assert.All(items, i => Assert.True(i.TryGetProperty("finalizedAt", out _)));
    }

    [Fact]
    public async Task List_OfACommissionArticle_PagesBy50()
    {
        var sales = new SaleApi(_stock.Factory);
        var register = await SaleApi.SeedRegisterAsync(_stock.Factory);
        var article = await SaleApi.SeedCommissionArticleAsync(_stock.Factory);
        for (var i = 1; i <= 52; i++)
        {
            await sales.SellAsync(register.RegisterId, SaleApi.Line(article, i, 1m));
        }

        using var admin = _stock.Admin();

        var second = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article, "?page=2")));

        Assert.Equal(52, second.GetProperty("matchCount").GetInt32());
        Assert.Equal(2, second.GetProperty("pageCount").GetInt32());
        Assert.Equal([2m, 1m], second.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("count").GetDecimal()));
    }

    [Fact]
    public async Task List_OfANormalArticle_HasNoCount()
    {
        using var admin = _stock.Admin();
        var (seed, article, _) = await OneArticle(admin);
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, 4m);

        var page = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article)));

        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("count").ValueKind);
    }

    [Fact]
    public async Task List_WithoutMovements_IsEmptyWithOnePage()
    {
        using var admin = _stock.Admin();
        var (_, article, _) = await OneArticle(admin);

        var page = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article)));

        Assert.Empty(page.GetProperty("items").EnumerateArray());
        Assert.Equal(1, page.GetProperty("pageCount").GetInt32());
        Assert.Equal(0, page.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task List_PagesBy50_AndAPageBeyondTheLastIsEmpty()
    {
        using var admin = _stock.Admin();
        var (seed, article, _) = await OneArticle(admin);
        var (location, _) = await _stock.CreateLocation(admin);
        var ids = new List<Guid>();
        for (var i = 0; i < 53; i++)
        {
            ids.Add(await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, 1m));
        }

        var first = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article)));
        var second = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article, "?page=2")));
        var beyond = await ArticleApi.ReadJson(await admin.GetAsync(MovementsOf(article, "?page=3")));

        Assert.Equal(50, first.GetProperty("items").GetArrayLength());
        Assert.Equal(2, first.GetProperty("pageCount").GetInt32());
        Assert.Equal(53, first.GetProperty("matchCount").GetInt32());
        Assert.Equal(ids.AsEnumerable().Reverse().Take(50), first.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("movement").GetProperty("id").GetGuid()));
        Assert.Equal(ids.Take(3).Reverse(), second.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("movement").GetProperty("id").GetGuid()));
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        Assert.Equal(53, beyond.GetProperty("matchCount").GetInt32());
    }

    [Theory]
    [InlineData("0", "outOfRange")]
    [InlineData("-1", "outOfRange")]
    [InlineData("x", "invalidNumber")]
    public async Task List_WithAnInvalidPage_Is400(string page, string code)
    {
        using var admin = _stock.Admin();
        var (_, article, _) = await OneArticle(admin);

        var response = await admin.GetAsync(MovementsOf(article, $"?page={page}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], ArticleApi.Errors(await ArticleApi.ReadJson(response), "page"));
    }

    [Fact]
    public async Task List_OfAnUnknownArticle_Is404()
    {
        using var admin = _stock.Admin();

        var response = await admin.GetAsync(MovementsOf(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_NeedsThePermissionToViewMovements(Caller caller, HttpStatusCode expected)
    {
        using var admin = _stock.Admin();
        var (_, article, _) = await OneArticle(admin);
        using var client = _stock.As(caller);

        var response = await client.GetAsync(MovementsOf(article));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Deactivate_WithStock_Is409HasStock_WithTheTotal_AndChangesNothing()
    {
        using var admin = _stock.Admin();
        var (seed, article, etag) = await OneArticle(admin);
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, 2.5m);

        var response = await SetActive(admin, article, false, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ArticleApi.ReadJson(response);
        Assert.Equal("hasStock", problem.GetProperty("code").GetString());
        Assert.Equal(2.5m, problem.GetProperty("stockTotal").GetDecimal());
        var current = await admin.GetAsync($"{ArticleApi.Url}/{article}");
        Assert.True((await ArticleApi.ReadJson(current)).GetProperty("isActive").GetBoolean());
        Assert.Equal(etag, current.Headers.ETag!.Tag);
        Assert.Equal(["Created"], ArticleApi.Events(await _stock.Articles.History(admin, article)));
    }

    [Fact]
    public async Task Deactivate_WhenTheTotalIsZeroAgain_IsAllowed_AndReactivationWorks()
    {
        using var admin = _stock.Admin();
        var (seed, article, etag) = await OneArticle(admin);
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, 3m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, -3m);

        var off = await SetActive(admin, article, false, etag);
        var on = await SetActive(admin, article, true, off.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
    }

    [Fact]
    public async Task Reactivate_AndEdit_WithStock_AreNotAffected()
    {
        using var admin = _stock.Admin();
        var (seed, article, etag) = await OneArticle(admin);
        var off = await SetActive(admin, article, false, etag);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var (location, _) = await _stock.CreateLocation(admin);
        await _stock.InsertFinalizedDelivery(seed.VendorId, article, location, 4m);
        var current = await admin.GetAsync($"{ArticleApi.Url}/{article}");

        var on = await SetActive(admin, article, true, current.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var edit = await admin.SendAsync(ArticleApi.Request(
            HttpMethod.Put,
            $"{ArticleApi.Url}/{article}",
            on.Headers.ETag!.Tag,
            ArticleApi.Body(seed, UniqueName("Umbenannt")).ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
    }

    [Fact]
    public async Task Race_DeactivationAgainstAFinalizingDelivery_NeverDeactivatesAnArticleWhoseStockWasBooked()
    {
        using var admin = _stock.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var (seed, article, etag) = await OneArticle(admin);
            var (location, _) = await _stock.CreateLocation(admin);
            var draft = await _stock.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
            using var clientA = _stock.Admin();
            using var clientB = _stock.Admin();
            using var gate = new ManualResetEventSlim(false);
            var finalize = Task.Run(() =>
            {
                gate.Wait();
                return _stock.Finalize(clientA, draft.Id, draft.ETag);
            });
            var deactivate = Task.Run(() =>
            {
                gate.Wait();
                return SetActive(clientB, article, false, etag);
            });
            gate.Set();

            var finalized = await finalize;
            var deactivated = await deactivate;

            var isActive = (await ArticleApi.ReadJson(await admin.GetAsync($"{ArticleApi.Url}/{article}"))).GetProperty("isActive").GetBoolean();
            if (deactivated.StatusCode == HttpStatusCode.Conflict)
            {
                Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);
                // The finalize committed first: the refusal reports the booked stock and the article stays active.
                var problem = await ArticleApi.ReadJson(deactivated);
                Assert.Equal("hasStock", problem.GetProperty("code").GetString());
                Assert.Equal(5m, problem.GetProperty("stockTotal").GetDecimal());
                Assert.True(isActive);
            }
            else
            {
                // The deactivation committed first, while the stock was 0: the finalize is refused (C13) and books nothing.
                Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, finalized.StatusCode);
                Assert.Equal("articleInactive", (await ArticleApi.ReadJson(finalized)).GetProperty("code").GetString());
                Assert.False(isActive);
            }

            await _stock.AssertNoNegativeStock();
        }
    }
}
