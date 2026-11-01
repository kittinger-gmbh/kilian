using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Stock.StockApi;

namespace Kilian.Api.IntegrationTests.Stock;

/// <summary>
/// Races on the finalize and revert paths (research R6, R7): the same draft finalized twice at once writes the ledger once, and the same
/// movement reverted twice at once yields exactly one revert draft.
/// </summary>
public sealed class FinalizeRaceTests : IClassFixture<KilianFactory>
{
    private const int Rounds = 6;

    private readonly StockApi _api;

    public FinalizeRaceTests(KilianFactory factory) => _api = new StockApi(factory);

    private static Task<HttpResponseMessage> Revert(HttpClient client, Guid id) =>
        client.PostAsync($"{MovementsUrl}/{id}/revert", null);

    /// <summary>Starts both requests behind one gate so they hit the server at the same time.</summary>
    private static async Task<HttpResponseMessage[]> Parallel(params Func<Task<HttpResponseMessage>>[] requests)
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

    [Fact]
    public async Task Race_DoubleFinalizeOfOneDraft_WritesTheLedgerOnce()
    {
        using var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var seed = await _api.Articles.SeedMasterData(admin);
            var (location, _) = await _api.CreateLocation(admin);
            var (article, _, _, _) = await _api.CreateArticle(admin, seed);
            var draft = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();

            var responses = await Parallel(
                () => _api.Finalize(clientA, draft.Id, draft.ETag),
                () => _api.Finalize(clientB, draft.Id, draft.ETag));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            var loser = Assert.Single(responses, r => r.StatusCode != HttpStatusCode.OK);
            if (loser.StatusCode == HttpStatusCode.Conflict)
            {
                Assert.Equal("notDraft", (await ArticleApi.ReadJson(loser)).GetProperty("code").GetString());
            }
            else
            {
                Assert.Equal(HttpStatusCode.PreconditionFailed, loser.StatusCode);
            }

            Assert.Equal("finalized", await _api.StatusOf(draft.Id));
            var entry = Assert.Single(await _api.Entries(draft.Id));
            Assert.Equal((article, location, 5m), entry);
            Assert.Equal(5m, await _api.Scalar<decimal>(
                "SELECT COALESCE(SUM(Delta), 0) FROM StockEntries WHERE ArticleId = @article", ("@article", article)));
            await _api.AssertNoNegativeStock();
        }
    }

    [Fact]
    public async Task Race_TwoRevertsOfOneMovement_YieldExactlyOneRevertDraft()
    {
        using var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var seed = await _api.Articles.SeedMasterData(admin);
            var (location, _) = await _api.CreateLocation(admin);
            var (article, _, _, _) = await _api.CreateArticle(admin, seed);
            var delivery = await _api.CreateDraft(admin, Delivery(seed.VendorId, [location], Line(Guid.NewGuid(), article, (location, "5"))));
            Assert.Equal(HttpStatusCode.OK, (await _api.Finalize(admin, delivery.Id, delivery.ETag)).StatusCode);
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();

            var responses = await Parallel(() => Revert(clientA, delivery.Id), () => Revert(clientB, delivery.Id));

            var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var refusal = await ArticleApi.ReadJson(refused);
            Assert.Equal("alreadyReverted", refusal.GetProperty("code").GetString());
            var revertId = (await ArticleApi.ReadJson(created)).GetProperty("id").GetGuid();
            Assert.Equal(revertId, refusal.GetProperty("movement").GetProperty("id").GetGuid());
            Assert.Equal(1, await _api.Scalar<int>(
                "SELECT COUNT(*) FROM StockMovements WHERE RevertsMovementId = @id", ("@id", delivery.Id)));
            Assert.Equal("draft", await _api.StatusOf(revertId));
            Assert.Empty(await _api.Entries(revertId));
            await _api.AssertNoNegativeStock();
        }
    }
}
