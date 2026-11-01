using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Transfers (User story 5, research R6 steps 3 to 6): create and save with the stock at the source as <c>available</c>, finalize with
/// a pair of ledger rows per line, the refusal that writes nothing (<c>insufficientStock</c>), and the races that the article and
/// location locks decide (parallel transfers emptying one source; finalize against deactivating a location).
/// </summary>
public sealed class TransferTests : IClassFixture<KilianFactory>
{
    private readonly StockApi _api;

    public TransferTests(KilianFactory factory) => _api = new StockApi(factory);

    private static JsonObject Transfer(Guid? source, Guid? destination, params JsonObject[] lines) => new()
    {
        ["type"] = "transfer",
        ["sourceLocationId"] = source?.ToString(),
        ["destinationLocationId"] = destination?.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    private static JsonObject TransferLine(Guid id, Guid article, string quantity) => new()
    {
        ["id"] = id.ToString(),
        ["articleId"] = article.ToString(),
        ["quantity"] = JsonNode.Parse(quantity),
    };

    private static async Task<JsonElement> Refusal(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ArticleApi.ReadJson(response);
    }

    private sealed record Scenario(ArticleApi.Seed Seed, Guid Source, Guid Destination, Guid Article);

    /// <summary>An article with <paramref name="stock"/> pieces in the source location; the destination is empty.</summary>
    private async Task<Scenario> Stocked(HttpClient admin, decimal stock = 5m)
    {
        var seed = await _api.Articles.SeedMasterData(admin);
        var (source, _) = await _api.CreateLocation(admin);
        var (destination, _) = await _api.CreateLocation(admin);
        var (article, _, _, _) = await _api.CreateArticle(admin, seed);
        await _api.InsertFinalizedDelivery(seed.VendorId, article, source, stock);
        return new Scenario(seed, source, destination, article);
    }

    private Task<decimal> StockAt(Guid article, Guid location) =>
        _api.Scalar<decimal>(
            "SELECT COALESCE(SUM(Delta), 0) FROM StockEntries WHERE ArticleId = @article AND LocationId = @location",
            ("@article", article), ("@location", location));

    private Task<decimal> StockOf(Guid article) =>
        _api.Scalar<decimal>("SELECT COALESCE(SUM(Delta), 0) FROM StockEntries WHERE ArticleId = @article", ("@article", article));

    /// <summary>A saved transfer draft of one line; returns its id and the ETag to finalize with.</summary>
    private async Task<(Guid Id, string ETag, Guid LineId)> SavedTransfer(HttpClient client, Scenario scenario, string quantity)
    {
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(client, Transfer(scenario.Source, scenario.Destination));
        var saved = await _api.Save(client, draft.Id, draft.ETag, Transfer(scenario.Source, scenario.Destination, TransferLine(line, scenario.Article, quantity)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return (draft.Id, saved.Headers.ETag!.Tag, line);
    }

    // ---- create and save

    [Fact]
    public async Task Create_StartsADraft_WithTheFixedReason()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);

        var draft = await _api.CreateDraft(admin, Transfer(scenario.Source, scenario.Destination));

        Assert.Equal("transfer", draft.Body.GetProperty("type").GetString());
        Assert.Equal("draft", draft.Body.GetProperty("status").GetString());
        Assert.Equal("Umlagerung", draft.Body.GetProperty("reason").GetProperty("name").GetString());
        Assert.Equal(scenario.Source, draft.Body.GetProperty("sourceLocation").GetProperty("id").GetGuid());
        Assert.Equal(scenario.Destination, draft.Body.GetProperty("destinationLocation").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Save_ShowsTheStockAtTheSourceAsAvailable()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Transfer(scenario.Source, scenario.Destination));

        var saved = await _api.Save(admin, draft.Id, draft.ETag, Transfer(
            scenario.Source,
            scenario.Destination,
            TransferLine(Guid.CreateVersion7(), scenario.Article, "3")));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var line = (await ArticleApi.ReadJson(saved)).GetProperty("lines")[0];
        Assert.Equal(5m, line.GetProperty("available").GetDecimal());
        Assert.Equal(3m, line.GetProperty("quantity").GetDecimal());
    }

    [Fact]
    public async Task Save_MoreThanAvailable_IsAllowedInADraft()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);

        var (id, _, _) = await SavedTransfer(admin, scenario, "7");

        Assert.Equal("draft", await _api.StatusOf(id));
    }

    // ---- finalize

    [Fact]
    public async Task Finalize_MovesTheStock_AndTheTotalStaysTheSame()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var (id, etag, _) = await SavedTransfer(admin, scenario, "3");

        var response = await _api.Finalize(admin, id, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("finalized", (await ArticleApi.ReadJson(response)).GetProperty("status").GetString());
        var entries = await _api.Entries(id);
        Assert.Equal(2, entries.Count);
        Assert.Contains((scenario.Article, scenario.Source, -3m), entries);
        Assert.Contains((scenario.Article, scenario.Destination, 3m), entries);
        Assert.Equal(2m, await StockAt(scenario.Article, scenario.Source));
        Assert.Equal(3m, await StockAt(scenario.Article, scenario.Destination));
        Assert.Equal(5m, await StockOf(scenario.Article));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_TheWholeStock_IsAllowed()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var (id, etag, _) = await SavedTransfer(admin, scenario, "5");

        var response = await _api.Finalize(admin, id, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0m, await StockAt(scenario.Article, scenario.Source));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_MoreThanAvailable_IsInsufficientStockAndWritesNothing()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var (id, etag, line) = await SavedTransfer(admin, scenario, "7");

        var body = await Refusal(await _api.Finalize(admin, id, etag), HttpStatusCode.Conflict);

        Assert.Equal("insufficientStock", body.GetProperty("code").GetString());
        var refused = Assert.Single(body.GetProperty("lines").EnumerateArray());
        Assert.Equal(line, refused.GetProperty("lineId").GetGuid());
        Assert.Equal(scenario.Article, refused.GetProperty("articleId").GetGuid());
        Assert.Equal(scenario.Source, refused.GetProperty("locationId").GetGuid());
        Assert.Equal(5m, refused.GetProperty("available").GetDecimal());
        Assert.Equal("draft", await _api.StatusOf(id));
        Assert.Empty(await _api.Entries(id));
        Assert.Equal(5m, await StockAt(scenario.Article, scenario.Source));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutSourceAndDestination_IsIncomplete()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Transfer(null, null));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Transfer(null, null, TransferLine(Guid.CreateVersion7(), scenario.Article, "1")));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("incomplete", body.GetProperty("code").GetString());
        Assert.Equal(["source", "destination"], body.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_WithoutLines_IsNoLines()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var draft = await _api.CreateDraft(admin, Transfer(scenario.Source, scenario.Destination));

        var body = await Refusal(await _api.Finalize(admin, draft.Id, draft.ETag), HttpStatusCode.Conflict);

        Assert.Equal("noLines", body.GetProperty("code").GetString());
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_LineWithoutQuantity_IsZeroQuantity()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var line = Guid.CreateVersion7();
        var draft = await _api.CreateDraft(admin, Transfer(scenario.Source, scenario.Destination));
        var saved = await _api.Save(admin, draft.Id, draft.ETag, Transfer(
            scenario.Source,
            scenario.Destination,
            new JsonObject { ["id"] = line.ToString(), ["articleId"] = scenario.Article.ToString() }));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, draft.Id, saved.Headers.ETag!.Tag), HttpStatusCode.Conflict);

        Assert.Equal("zeroQuantity", body.GetProperty("code").GetString());
        Assert.Equal([line], body.GetProperty("lineIds").EnumerateArray().Select(l => l.GetGuid()));
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Finalize_DeactivatedDestination_IsLocationInactive()
    {
        using var admin = _api.Admin();
        var scenario = await Stocked(admin);
        var (id, etag, _) = await SavedTransfer(admin, scenario, "1");
        var destination = await admin.GetAsync($"{LocationsUrl}/{scenario.Destination}");
        var deactivated = await _api.DeactivateLocation(admin, scenario.Destination, destination.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var body = await Refusal(await _api.Finalize(admin, id, etag), HttpStatusCode.Conflict);

        Assert.Equal("locationInactive", body.GetProperty("code").GetString());
        Assert.Equal([scenario.Destination], body.GetProperty("locationIds").EnumerateArray().Select(l => l.GetGuid()));
        await _api.AssertNoNegativeStock();
    }

    // ---- races

    [Fact]
    public async Task Race_TwoTransfersTakingTheWholeSource_OneSucceedsAndTheOtherIsInsufficientStock()
    {
        using var admin = _api.Admin();
        for (var round = 0; round < 5; round++)
        {
            var scenario = await Stocked(admin);
            var first = await SavedTransfer(admin, scenario, "5");
            var second = await SavedTransfer(admin, scenario, "5");
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();
            using var gate = new ManualResetEventSlim(false);

            Task<HttpResponseMessage> Start(HttpClient client, (Guid Id, string ETag, Guid LineId) draft) => Task.Run(() =>
            {
                gate.Wait();
                return _api.Finalize(client, draft.Id, draft.ETag);
            });

            var tasks = new[] { Start(clientA, first), Start(clientB, second) };
            gate.Set();
            var responses = await Task.WhenAll(tasks);

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            var refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var body = await ArticleApi.ReadJson(refused);
            Assert.Equal("insufficientStock", body.GetProperty("code").GetString());
            Assert.Equal(0m, body.GetProperty("lines")[0].GetProperty("available").GetDecimal());
            Assert.Equal(0m, await StockAt(scenario.Article, scenario.Source));
            Assert.Equal(5m, await StockAt(scenario.Article, scenario.Destination));
            Assert.Equal(5m, await StockOf(scenario.Article));
            Assert.Equal(1, await _api.Scalar<int>(
                "SELECT COUNT(*) FROM StockMovements WHERE Id IN (@a, @b) AND Status = 2",
                ("@a", first.Id), ("@b", second.Id)));
        }
        await _api.AssertNoNegativeStock();
    }

    [Fact]
    public async Task Race_FinalizeAgainstDeactivatingTheEmptyDestination_ExactlyOneWins()
    {
        using var admin = _api.Admin();
        var transferFirst = 0;
        var deactivationFirst = 0;
        for (var round = 0; round < 6; round++)
        {
            var scenario = await Stocked(admin);
            var (id, etag, _) = await SavedTransfer(admin, scenario, "2");
            var destination = await admin.GetAsync($"{LocationsUrl}/{scenario.Destination}");
            var destinationETag = destination.Headers.ETag!.Tag;
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();
            using var gate = new ManualResetEventSlim(false);

            var finalize = Task.Run(() =>
            {
                gate.Wait();
                return _api.Finalize(clientA, id, etag);
            });
            var deactivate = Task.Run(() =>
            {
                gate.Wait();
                return _api.DeactivateLocation(clientB, scenario.Destination, destinationETag);
            });
            gate.Set();
            var finalized = await finalize;
            var deactivated = await deactivate;

            if (finalized.StatusCode == HttpStatusCode.OK)
            {
                // The transfer put stock into the destination first, so the deactivation must be refused.
                transferFirst++;
                var refusal = await Refusal(deactivated, HttpStatusCode.Conflict);
                Assert.Equal("hasStock", refusal.GetProperty("code").GetString());
                Assert.Equal(2m, await StockAt(scenario.Article, scenario.Destination));
            }
            else
            {
                // The destination was deactivated first, so the transfer must be refused and write nothing.
                deactivationFirst++;
                Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
                var refusal = await Refusal(finalized, HttpStatusCode.Conflict);
                Assert.Equal("locationInactive", refusal.GetProperty("code").GetString());
                Assert.Equal("draft", await _api.StatusOf(id));
                Assert.Empty(await _api.Entries(id));
            }
        }

        Assert.Equal(6, transferFirst + deactivationFirst);
        await _api.AssertNoNegativeStock();
    }
}
