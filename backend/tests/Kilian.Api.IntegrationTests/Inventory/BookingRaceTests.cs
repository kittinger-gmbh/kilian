using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Races around booking and creating runs (User story 6, research R4 and R8, SC-006): two parallel <c>bookInventoryRun</c> requests with the
/// same <c>If-Match</c> write exactly one movement; a booking in parallel with the finalization of a transfer at the same location ends in
/// one of the two committed orders without a deadlock reaching the caller; two parallel run creations for one location give one run and one
/// <c>runExists</c>. The clock stands on <see cref="KilianFactory.FixedNow"/>; the runs are for <see cref="InventoryApi.Yesterday"/>.
/// </summary>
public sealed class BookingRaceTests : IClassFixture<KilianFactory>
{
    private const int Rounds = 5;

    private static readonly DateTimeOffset BeforeAnyCutoff = new(2026, 3, 10, 8, 0, 0, TimeSpan.Zero);

    private readonly InventoryApi _api;

    public BookingRaceTests(KilianFactory factory) => _api = new InventoryApi(factory);

    /// <summary>Starts all requests behind one gate so they hit the server at the same time.</summary>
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

    private static JsonObject Expected(int count, decimal value) => new()
    {
        ["expectedArticleCount"] = JsonValue.Create(count),
        ["expectedValueChange"] = JsonValue.Create(value),
    };

    private static Task<HttpResponseMessage> Book(HttpClient client, Guid run, string etag, JsonObject body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run}/book", body, etag));

    /// <summary>A closed run with one article: stock 5 before the cutoff, counted 3 (a change of -2 at 4.00 each, value change -8.00).</summary>
    private sealed record Closed(Guid Location, Guid Run, string ETag, Guid Article, ArticleApi.Seed Seed);

    private async Task<Closed> ClosedRun(HttpClient admin)
    {
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = (await _api.Stock.CreateLocation(admin)).Id;
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed, StockApi.UniqueName("Wettlauf"));
        await _api.SetArticleValuation(article, 4m);
        var run = await _api.CreateRun(location, InventoryApi.Yesterday);
        await _api.SeedLedger(location, article, seed.VendorId, 5m, BeforeAnyCutoff);
        await _api.SeedEntry(run.Id, article, 3m, 4m);
        var closed = await _api.Close(admin, run.Id, run.ETag);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        return new Closed(location, run.Id, closed.Headers.ETag!.Tag, article, seed);
    }

    [Fact]
    public async Task Race_TwoBookingsWithTheSameIfMatch_WriteExactlyOneMovement()
    {
        var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var closed = await ClosedRun(admin);
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();

            var responses = await Parallel(
                () => Book(clientA, closed.Run, closed.ETag, Expected(1, -8m)),
                () => Book(clientB, closed.Run, closed.ETag, Expected(1, -8m)));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            var loser = Assert.Single(responses, r => r.StatusCode != HttpStatusCode.OK);
            if (loser.StatusCode == HttpStatusCode.Conflict)
            {
                Assert.Equal("booked", InventoryApi.Code(await InventoryApi.ReadJson(loser)));
            }
            else
            {
                Assert.Equal(HttpStatusCode.PreconditionFailed, loser.StatusCode);
            }

            Assert.Equal((byte)3, await _api.StatusOf(closed.Run));
            Assert.Equal(1, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE InventoryRunId = @run", ("@run", closed.Run)));
            Assert.Equal(1, await _api.Stock.Scalar<int>(
                "SELECT COUNT(*) FROM StockEntries e JOIN StockMovements m ON m.Id = e.MovementId WHERE m.InventoryRunId = @run",
                ("@run", closed.Run)));
            Assert.Equal(1, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM InventoryBookingLines WHERE RunId = @run", ("@run", closed.Run)));
        }
    }

    private static JsonObject Transfer(Guid source, Guid destination, params JsonObject[] lines) => new()
    {
        ["type"] = "transfer",
        ["sourceLocationId"] = source.ToString(),
        ["destinationLocationId"] = destination.ToString(),
        ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()),
    };

    [Fact]
    public async Task Race_BookingAgainstAFinalizedTransferAtTheSameLocation_EndsInOneCommittedOrder()
    {
        var admin = _api.Admin();
        var transferFirst = 0;
        var bookingFirst = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var closed = await ClosedRun(admin);
            var destination = (await _api.Stock.CreateLocation(admin)).Id;
            var line = new JsonObject
            {
                ["id"] = Guid.CreateVersion7().ToString(),
                ["articleId"] = closed.Article.ToString(),
                ["quantity"] = JsonNode.Parse("4"),
            };
            var draft = await _api.Stock.CreateDraft(admin, Transfer(closed.Location, destination));
            var saved = await _api.Stock.Save(admin, draft.Id, draft.ETag, Transfer(closed.Location, destination, line));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var transferETag = saved.Headers.ETag!.Tag;
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();

            var responses = await Parallel(
                () => Book(clientA, closed.Run, closed.ETag, Expected(1, -8m)),
                () => _api.Stock.Finalize(clientB, draft.Id, transferETag));
            var book = responses[0];
            var transfer = responses[1];

            // The booking never depends on movements after the cutoff, so it always succeeds; the transfer takes 4 of the 5 pieces
            // and is refused for insufficient stock exactly when the booking (-2) was committed first.
            Assert.Equal(HttpStatusCode.OK, book.StatusCode);
            var movements = await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE InventoryRunId = @run", ("@run", closed.Run));
            Assert.Equal(1, movements);
            var stock = await _api.Stock.Scalar<decimal>(
                "SELECT COALESCE(SUM(Delta), 0) FROM StockEntries WHERE ArticleId = @article AND LocationId = @location",
                ("@article", closed.Article),
                ("@location", closed.Location));
            if (transfer.StatusCode == HttpStatusCode.OK)
            {
                transferFirst++;
                // 5 - 2 (booking) - 4 (transfer): negative stock after a booking is allowed.
                Assert.Equal(-1m, stock);
            }
            else
            {
                bookingFirst++;
                Assert.Equal(HttpStatusCode.Conflict, transfer.StatusCode);
                Assert.Equal("insufficientStock", InventoryApi.Code(await InventoryApi.ReadJson(transfer)));
                Assert.Equal(3m, stock);
            }

            // The stock at the Stichzeitpunkt equals the count in both orders.
            Assert.Equal(3m, await _api.Stock.Scalar<decimal>(
                "SELECT COALESCE(SUM(Delta), 0) FROM StockEntries WHERE ArticleId = @article AND LocationId = @location AND EffectiveAt < @cutoff",
                ("@article", closed.Article),
                ("@location", closed.Location),
                ("@cutoff", InventoryApi.CutoffOf(InventoryApi.Yesterday))));
        }

        Assert.Equal(Rounds, transferFirst + bookingFirst);
    }

    [Fact]
    public async Task Race_TwoRunCreationsForOneLocation_YieldOneRunAndRunExists()
    {
        var admin = _api.Admin();
        for (var round = 0; round < Rounds; round++)
        {
            var location = (await _api.Stock.CreateLocation(admin)).Id;
            using var clientA = _api.Admin();
            using var clientB = _api.Admin();

            var responses = await Parallel(
                () => _api.Create(clientA, InventoryApi.Input(location, InventoryApi.Yesterday)),
                () => _api.Create(clientB, InventoryApi.Input(location, InventoryApi.Today)));

            var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var refusal = await InventoryApi.ReadJson(refused);
            Assert.Equal("runExists", InventoryApi.Code(refusal));
            Assert.Equal((await InventoryApi.ReadJson(created)).GetProperty("id").GetGuid(), refusal.GetProperty("run").GetProperty("id").GetGuid());
            Assert.Equal(1, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM InventoryRuns WHERE LocationId = @location", ("@location", location)));
        }
    }
}
