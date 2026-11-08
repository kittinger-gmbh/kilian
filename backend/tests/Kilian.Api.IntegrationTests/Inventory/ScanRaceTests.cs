using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Races around scans and manual entries (User story 2 and 3, research R5, SC-006): twenty parallel scans with distinct ids give twenty
/// entries; one id sent five times in parallel gives one entry and the same entry in every answer; a "Bewertung merken" in parallel with
/// scans of the same article loses no update (every entry that is not adjusted ends with the new default); a close in parallel with scans
/// leaves no entry that was created after the close.
/// </summary>
public sealed class ScanRaceTests : IClassFixture<KilianFactory>
{
    private const int Rounds = 5;

    private readonly InventoryApi _api;

    public ScanRaceTests(KilianFactory factory) => _api = new InventoryApi(factory);

    /// <summary>Starts all requests behind one gate so they hit the server at the same time.</summary>
    private static async Task<HttpResponseMessage[]> Parallel(IEnumerable<Func<Task<HttpResponseMessage>>> requests)
    {
        using var gate = new ManualResetEventSlim(false);
        var tasks = requests.Select(request => Task.Run(() =>
        {
            gate.Wait();
            return request();
        })).ToArray();
        gate.Set();
        return await Task.WhenAll(tasks);
    }

    private async Task<(Guid Id, string Ean, ArticleApi.Seed Seed)> NewArticle(HttpClient admin)
    {
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var ean = ArticleApi.NewEan();
        var (id, _, _) = await _api.Stock.CreateArticle(admin, seed, null, ean);
        return (id, ean, seed);
    }

    private async Task<InventoryApi.Run> NewRun(HttpClient admin, DateOnly? date = null) =>
        await _api.CreateRun((await _api.Stock.CreateLocation(admin)).Id, date ?? InventoryApi.Today);

    [Fact]
    public async Task Race_TwentyScansWithDistinctIds_GiveTwentyEntries()
    {
        var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var article = await NewArticle(admin);
            var run = await NewRun(admin);
            var clients = Enumerable.Range(0, 20).Select(_ => _api.Admin()).ToArray();

            var responses = await Parallel(clients.Select(client => (Func<Task<HttpResponseMessage>>)(() =>
                _api.Scan(client, run.Id, Guid.CreateVersion7(), article.Ean))));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            Assert.Equal(20, await _api.EntryCount(run.Id));
            Assert.Equal(20, await _api.Stock.Scalar<int>(
                "SELECT COUNT(DISTINCT Id) FROM InventoryEntries WHERE RunId = @run", ("@run", run.Id)));
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }

    [Fact]
    public async Task Race_TheSameIdFiveTimes_GivesOneEntry_AndEveryAnswerIsThatEntry()
    {
        var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var article = await NewArticle(admin);
            var run = await NewRun(admin);
            var entryId = Guid.CreateVersion7();
            var clients = Enumerable.Range(0, 5).Select(_ => _api.Admin()).ToArray();

            var responses = await Parallel(clients.Select(client => (Func<Task<HttpResponseMessage>>)(() =>
                _api.Scan(client, run.Id, entryId, article.Ean))));

            Assert.All(responses, r => Assert.True(
                r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"unexpected {(int)r.StatusCode}"));
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created);
            foreach (var response in responses)
            {
                var body = await InventoryApi.ReadJson(response);
                Assert.Equal(entryId, body.GetProperty("id").GetGuid());
                Assert.Equal(1m, body.GetProperty("quantity").GetDecimal());
            }

            Assert.Equal(1, await _api.EntryCount(run.Id));
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }

    [Fact]
    public async Task Race_RememberValuationAgainstScans_LosesNoUpdate()
    {
        var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var article = await NewArticle(admin);
            await _api.SetArticleValuation(article.Id, 4m);
            var runA = await NewRun(admin);
            var runB = await NewRun(admin);
            await _api.SeedEntry(runA.Id, article.Id, 2m, 4m);
            await _api.SeedEntry(runB.Id, article.Id, 2m, 4m);
            var etagResponse = await admin.GetAsync($"{ArticleApi.Url}/{article.Id}");
            Assert.Equal(HttpStatusCode.OK, etagResponse.StatusCode);
            var articleEtag = etagResponse.Headers.ETag!.Tag;
            var clients = Enumerable.Range(0, 13).Select(_ => _api.Admin()).ToArray();

            var requests = new List<Func<Task<HttpResponseMessage>>>
            {
                () => clients[0].SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{runA.Id}/entries", new JsonObject
                {
                    ["id"] = Guid.CreateVersion7().ToString(),
                    ["articleId"] = article.Id.ToString(),
                    ["quantity"] = JsonNode.Parse("1"),
                    ["valuation"] = JsonNode.Parse("7.5"),
                    ["rememberValuation"] = true,
                    ["articleEtag"] = articleEtag,
                })),
            };
            for (var i = 1; i < clients.Length; i++)
            {
                var client = clients[i];
                var run = i % 2 == 0 ? runA : runB;
                requests.Add(() => _api.Scan(client, run.Id, Guid.CreateVersion7(), article.Ean));
            }

            var responses = await Parallel(requests);

            Assert.Equal(HttpStatusCode.Created, responses[0].StatusCode);
            Assert.All(responses.Skip(1), r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            Assert.Equal(2 + 1 + 6 + 6, await _api.Stock.Scalar<int>(
                "SELECT COUNT(*) FROM InventoryEntries WHERE ArticleId = @article", ("@article", article.Id)));
            Assert.Equal(7.5m, await _api.Stock.Scalar<decimal>("SELECT Valuation FROM Articles WHERE Id = @id", ("@id", article.Id)));
            Assert.Equal(0, await _api.Stock.Scalar<int>(
                "SELECT COUNT(*) FROM InventoryEntries WHERE ArticleId = @article AND IsValuationAdjusted = 0 AND Valuation <> 7.5",
                ("@article", article.Id)));
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }

    [Fact]
    public async Task Race_CloseAgainstScans_LeavesNoEntryAfterTheClose()
    {
        var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var article = await NewArticle(admin);
            var run = await NewRun(admin, InventoryApi.Yesterday);
            await _api.SeedEntry(run.Id, article.Id, 1m, 4m); // a run without entries cannot be closed
            var clients = Enumerable.Range(0, 11).Select(_ => _api.Admin()).ToArray();

            var requests = new List<Func<Task<HttpResponseMessage>>> { () => _api.Close(clients[0], run.Id, run.ETag) };
            for (var i = 1; i < clients.Length; i++)
            {
                var client = clients[i];
                requests.Add(() => _api.Scan(client, run.Id, Guid.CreateVersion7(), article.Ean));
            }

            var responses = await Parallel(requests);

            Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
            Assert.Equal((byte)2, await _api.StatusOf(run.Id));
            var created = 0;
            foreach (var response in responses.Skip(1))
            {
                if (response.StatusCode == HttpStatusCode.Created)
                {
                    created++;
                }
                else
                {
                    Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                    Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(response)));
                }
            }

            // Every scan that was answered 201 is stored, every refused one is not: nothing slipped in after the close.
            Assert.Equal(created + 1, await _api.EntryCount(run.Id));
            Assert.Equal(0, await _api.Stock.Scalar<int>(
                "SELECT COUNT(*) FROM InventoryEntries e JOIN InventoryRuns r ON r.Id = e.RunId WHERE e.RunId = @run AND e.CreatedByName <> 'Seed' AND e.CreatedAt > r.LastChangedAt",
                ("@run", run.Id)));

            // A scan after the close is refused for good.
            var late = await _api.Scan(clients[1], run.Id, Guid.CreateVersion7(), article.Ean);
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
            Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(late)));
            Assert.Equal(created + 1, await _api.EntryCount(run.Id));
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }
}
