using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.Labels;
using Kilian.Api.Printers;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// Races of the label print (feature 006, T040, SC-006, research R9): parallel prints with different or equal <c>jobId</c>s, a duplicated
/// doorbell (two parallel fetches), the expiry racing a late fetch, and exactly the requested labels per job. Every status change is one
/// conditional update, so exactly one of two racing transitions wins. Tests with time travel have their own host and fake clock.
/// </summary>
public sealed class LabelRaceTests
{
    private static async Task<HttpResponseMessage> Send(Task<HttpResponseMessage> task) => await task.WaitAsync(LabelApi.Patience);

    private static async Task<int> Copies(HttpResponseMessage fetch)
    {
        var document = await LabelApi.ReadGzipDocument(fetch);
        return document.GetProperty("labels").EnumerateArray().Sum(label => label.GetProperty("copies").GetInt32());
    }

    [Fact]
    public async Task TwoParallelPrintsWithDifferentJobIds_BothComplete_AndAreNotMixed()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var first = await api.CreateArticle(admin, seed, sellingPrice: 1.10m);
        var second = await api.CreateArticle(admin, seed, sellingPrice: 2.20m);
        var jobA = Guid.NewGuid();
        var jobB = Guid.NewGuid();

        var printA = LabelApi.Print(admin, jobA, (first.Id, 2));
        var printB = LabelApi.Print(admin, jobB, (second.Id, 5));
        await api.WaitForStatus(jobA, LabelPrintStatus.Pending, printA);
        await api.WaitForStatus(jobB, LabelPrintStatus.Pending, printB);

        // The connector handles them in parallel as well.
        var fetches = await Task.WhenAll(LabelApi.Fetch(connector, jobA), LabelApi.Fetch(connector, jobB));
        Assert.All(fetches, fetch => Assert.Equal(HttpStatusCode.OK, fetch.StatusCode));
        Assert.Equal(2, await Copies(fetches[0]));
        Assert.Equal(5, await Copies(fetches[1]));
        var results = await Task.WhenAll(
            LabelApi.Result(connector, jobA, "{\"outcome\":\"sent\"}"),
            LabelApi.Result(connector, jobB, "{\"outcome\":\"sent\"}"));
        Assert.All(results, result => Assert.Equal(HttpStatusCode.NoContent, result.StatusCode));

        using var outcomeA = await Send(printA);
        using var outcomeB = await Send(printB);
        var bodyA = await LabelApi.ReadJson(outcomeA);
        var bodyB = await LabelApi.ReadJson(outcomeB);
        Assert.Equal("sent", bodyA.GetProperty("outcome").GetString());
        Assert.Equal("sent", bodyB.GetProperty("outcome").GetString());
        Assert.Equal(2, bodyA.GetProperty("labelCount").GetInt32());
        Assert.Equal(5, bodyB.GetProperty("labelCount").GetInt32());

        var rowA = await api.Job(jobA);
        var rowB = await api.Job(jobB);
        Assert.Equal((byte)LabelPrintStatus.Sent, rowA!.Status);
        Assert.Equal((byte)LabelPrintStatus.Sent, rowB!.Status);
        Assert.Contains(first.Id.ToString(), rowA.Items, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(second.Id.ToString(), rowA.Items, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(second.Id.ToString(), rowB.Items, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(first.Id.ToString(), rowB.Items, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TwoParallelPrintsWithTheSameJobId_YieldOneJob_AndBothGetTheOutcome()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();

        var first = LabelApi.Print(admin, jobId, (article.Id, 3));
        var second = LabelApi.Print(admin, jobId, (article.Id, 3));
        await api.WaitForStatus(jobId, LabelPrintStatus.Pending, first);
        Assert.Equal(1, await api.JobRowCount(jobId));

        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
            Assert.Equal(3, await Copies(fetch));
        }

        using (var result = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        using var outcomeFirst = await Send(first);
        using var outcomeSecond = await Send(second);
        foreach (var response in new[] { outcomeFirst, outcomeSecond })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await LabelApi.ReadJson(response);
            Assert.Equal("sent", body.GetProperty("outcome").GetString());
            Assert.Equal(3, body.GetProperty("labelCount").GetInt32());
        }

        Assert.Equal(1, await api.JobRowCount(jobId));
        using var again = await LabelApi.Fetch(connector, jobId);
        Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
    }

    [Fact]
    public async Task DuplicatedDoorbell_TwoParallelFetches_OneGets200AndOneGets410()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);

        for (var round = 0; round < 5; round++)
        {
            var jobId = Guid.NewGuid();
            var print = LabelApi.Print(admin, jobId, (article.Id, 4));
            await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

            var fetches = await Task.WhenAll(
                Task.Run(() => LabelApi.Fetch(connector, jobId)),
                Task.Run(() => LabelApi.Fetch(connector, jobId)));

            var codes = fetches.Select(fetch => fetch.StatusCode).OrderBy(code => (int)code).ToArray();
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Gone], codes);
            var winner = fetches.Single(fetch => fetch.StatusCode == HttpStatusCode.OK);
            Assert.Equal(4, await Copies(winner));
            Assert.Equal((byte)LabelPrintStatus.Fetched, (await api.Job(jobId))!.Status);

            using (var result = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
            {
                Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
            }

            using var outcome = await Send(print);
            Assert.Equal("sent", (await LabelApi.ReadJson(outcome)).GetProperty("outcome").GetString());
        }
    }

    [Fact]
    public async Task ExpiryRacingALateFetch_NeverPrintsAfterFailed()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);

        for (var round = 0; round < 5; round++)
        {
            var jobId = Guid.NewGuid();
            var print = LabelApi.Print(admin, jobId, (article.Id, 1));
            await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

            // The 5 s are over; the poll of the print request and the late fetch race for the Pending row.
            factory.Time.Advance(TimeSpan.FromSeconds(6));
            using var fetch = await Task.Run(() => LabelApi.Fetch(connector, jobId));

            if (fetch.StatusCode == HttpStatusCode.OK)
            {
                // The fetch won: the print request must wait for the result and report it, never "notReached".
                using (var result = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
                {
                    Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
                }

                using var outcome = await Send(print);
                Assert.Equal("sent", (await LabelApi.ReadJson(outcome)).GetProperty("outcome").GetString());
            }
            else
            {
                // The expiry won: the user was told "failed", so nothing may print.
                Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode);
                using var outcome = await Send(print);
                var body = await LabelApi.ReadJson(outcome);
                Assert.Equal("failed", body.GetProperty("outcome").GetString());
                Assert.Equal("notReached", body.GetProperty("reason").GetString());
                Assert.Equal((byte)LabelPrintStatus.Expired, (await api.Job(jobId))!.Status);
                using var again = await LabelApi.Fetch(connector, jobId);
                Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
                using var result = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}");
                Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
                Assert.Equal((byte)LabelPrintStatus.Expired, (await api.Job(jobId))!.Status);
            }
        }
    }

    [Fact]
    public async Task ExpiredJob_ParallelLateFetches_AllGet410_AndTheRowStaysExpired()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();
        var print = LabelApi.Print(admin, jobId, (article.Id, 1));
        await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        factory.Time.Advance(TimeSpan.FromSeconds(6));
        var fetches = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => LabelApi.Fetch(connector, jobId))));
        using var outcome = await Send(print);

        Assert.All(fetches, fetch => Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode));
        Assert.Equal("failed", (await LabelApi.ReadJson(outcome)).GetProperty("outcome").GetString());
        Assert.Equal((byte)LabelPrintStatus.Expired, (await api.Job(jobId))!.Status);
    }

    [Fact]
    public async Task ParallelJobs_EachPrintsExactlyTheRequestedLabels()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var articles = new[]
        {
            await api.CreateArticle(admin, seed),
            await api.CreateArticle(admin, seed),
            await api.CreateArticle(admin, seed),
        };
        var counts = new[] { 1, 7, 12 };
        var jobs = counts.Select(_ => Guid.NewGuid()).ToArray();

        var prints = jobs.Select((job, index) => LabelApi.Print(admin, job, (articles[index].Id, counts[index]))).ToArray();
        for (var index = 0; index < jobs.Length; index++)
        {
            await api.WaitForStatus(jobs[index], LabelPrintStatus.Pending, prints[index]);
        }

        var fetches = await Task.WhenAll(jobs.Select(job => Task.Run(() => LabelApi.Fetch(connector, job))));
        for (var index = 0; index < jobs.Length; index++)
        {
            Assert.Equal(HttpStatusCode.OK, fetches[index].StatusCode);
            var document = await LabelApi.ReadGzipDocument(fetches[index]);
            var label = Assert.Single(document.GetProperty("labels").EnumerateArray());
            Assert.Equal(counts[index], label.GetProperty("copies").GetInt32());
        }

        foreach (var job in jobs)
        {
            using var result = await LabelApi.Result(connector, job, "{\"outcome\":\"sent\"}");
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        for (var index = 0; index < jobs.Length; index++)
        {
            using var outcome = await Send(prints[index]);
            var body = await LabelApi.ReadJson(outcome);
            Assert.Equal("sent", body.GetProperty("outcome").GetString());
            Assert.Equal(counts[index], body.GetProperty("labelCount").GetInt32());
        }
    }

    [Fact]
    public async Task TwoPrintersInParallel_EachConnectorFetchesOnlyItsOwnJobs_AndNoJobIsFetchedTwice()
    {
        // Feature 011, T051: parallel prints to two printers from two clients; the two connectors race for every job of both printers.
        using var factory = PrinterApi.NewFactory();
        var printers = new PrinterApi(factory);
        var api = new LabelApi(factory);
        var first = await printers.SeedPrinter("Theke");
        var second = await printers.SeedPrinter("Lager");
        foreach (var printer in new[] { first, second })
        {
            printers.SetConnected(printer.Id, true);
            await printers.ReportState(printer, PrinterReportedStatus.Ready);
        }

        using var adminOne = api.Admin();
        using var adminTwo = api.Admin();
        using var firstConnector = printers.ConnectorClient(first);
        using var secondConnector = printers.ConnectorClient(second);
        var seed = await api.SeedMasterData(adminOne);
        var article = await api.CreateArticle(adminOne, seed);
        const int perPrinter = 4;
        var jobs = new List<(Guid Job, Guid Printer, Task<HttpResponseMessage> Print)>();
        for (var index = 0; index < perPrinter; index++)
        {
            var toFirst = Guid.NewGuid();
            var toSecond = Guid.NewGuid();
            jobs.Add((toFirst, first.Id, LabelApi.PrintFor(adminOne, first.Id, toFirst, (article.Id, index + 1))));
            jobs.Add((toSecond, second.Id, LabelApi.PrintFor(adminTwo, second.Id, toSecond, (article.Id, index + 1))));
        }

        foreach (var (job, _, print) in jobs)
        {
            await api.WaitForStatus(job, LabelPrintStatus.Pending, print);
        }

        // Both connectors try every job, each twice at once: only the owner wins, and only once.
        var attempts = new List<(HttpClient Connector, Guid ConnectorPrinter, Guid Job)>();
        foreach (var (job, _, _) in jobs)
        {
            for (var twice = 0; twice < 2; twice++)
            {
                attempts.Add((firstConnector, first.Id, job));
                attempts.Add((secondConnector, second.Id, job));
            }
        }

        var responses = await Task.WhenAll(attempts.Select(attempt => Task.Run(() => LabelApi.Fetch(attempt.Connector, attempt.Job))));
        var results = attempts.Zip(responses, (attempt, response) => (attempt.ConnectorPrinter, attempt.Job, response)).ToList();

        foreach (var (job, printer, _) in jobs)
        {
            var wins = results.Where(r => r.Job == job && r.response.StatusCode == HttpStatusCode.OK).ToList();
            var win = Assert.Single(wins);
            Assert.Equal(printer, win.ConnectorPrinter);
            Assert.All(
                results.Where(r => r.Job == job && r.response.StatusCode != HttpStatusCode.OK),
                r => Assert.Equal(HttpStatusCode.Gone, r.response.StatusCode));
        }

        foreach (var (job, printer, _) in jobs)
        {
            var owner = printer == first.Id ? firstConnector : secondConnector;
            using var sent = await LabelApi.Result(owner, job, "{\"outcome\":\"sent\"}");
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        foreach (var (job, printer, print) in jobs)
        {
            using var outcome = await Send(print);
            Assert.Equal("sent", (await LabelApi.ReadJson(outcome)).GetProperty("outcome").GetString());
            Assert.Equal(printer, (await api.Job(job))!.PrinterId);
        }

        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}
