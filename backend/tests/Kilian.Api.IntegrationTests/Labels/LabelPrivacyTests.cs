using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// Privacy of the label printing (feature 006, T071, principles III and IV): the actor's <c>oid</c> is stored only in
/// <c>LabelPrintJobs.ActorId</c> (purged after 24 h) and in the logs, never in a response body (print result, refusal, negotiate, job
/// document); the job document and the doorbell carry no user data; the log lines of the print service carry article ids but no article
/// names and no EANs.
/// </summary>
public sealed class LabelPrivacyTests
{
    private const string LogCategory = "Kilian.Api.Labels";
    private const string ActorName = "Privacy Person";
    private const string ActorUsername = "privacy.person@example.com";
    private const string ActorOid = "a7d3c1e2-5b4f-4e8a-9c6d-1f2e3d4c5b6a";

    private static readonly TokenOptions Actor = TestJwt.For(Caller.Admin) with
    {
        Oid = ActorOid,
        Name = ActorName,
        PreferredUsername = ActorUsername,
    };

    private sealed record LogEntry(string Category, string Text);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new LogEntry(category, formatter(state, exception) + exception));
        }
    }

    /// <summary>A client with a bearer token minted by the factory's signing key.</summary>
    private static HttpClient Bearer(HttpClient client, KilianFactory factory, TokenOptions options)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.Mint(options));
        return client;
    }

    /// <summary>An article whose name is known to the test, so the logs can be checked for it.</summary>
    private static async Task<Guid> CreateNamedArticle(HttpClient admin, ArticleApi.Seed seed, string name, string ean)
    {
        var body = ArticleApi.Body(seed, name, new JsonObject
        {
            ["eans"] = LabelApi.Strings(ean),
            ["sellingPrice"] = 9.90m,
        });
        using var response = await admin.PostAsync(ArticleApi.Url, ArticleApi.Json(body.ToJsonString()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ArticleApi.ReadJson(response)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task ActorOid_NeverAppearsInAResponseBody_OrInTheDoorbell()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var seedAdmin = factory.CreateClientAs(Caller.Admin);
        var seed = await api.SeedMasterData(seedAdmin);
        var article = await api.CreateArticle(seedAdmin, seed);
        using var admin = Bearer(factory.CreateClient(), factory, Actor);
        using var connector = api.Connector();
        var jobId = Guid.NewGuid();
        var bodies = new List<string>();

        var print = LabelApi.Print(admin, jobId, (article.Id, 2));
        await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        // The actor is stored in the job row, and nowhere else in the database as a response.
        Assert.Equal(ActorOid, await api.Articles.Scalar<string>("SELECT ActorId FROM LabelPrintJobs WHERE Id = @id", ("@id", jobId)));

        using (var negotiate = await connector.GetAsync(LabelApi.NegotiateUrl))
        {
            Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);
            bodies.Add(await negotiate.Content.ReadAsStringAsync());
        }

        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
            bodies.Add((await LabelApi.ReadGzipDocument(fetch)).GetRawText());
        }

        using (var second = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.Gone, second.StatusCode);
            bodies.Add(await second.Content.ReadAsStringAsync());
        }

        using (var sent = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using (var printed = await print.WaitAsync(LabelApi.Patience))
        {
            Assert.Equal(HttpStatusCode.OK, printed.StatusCode);
            bodies.Add(await printed.Content.ReadAsStringAsync());
        }

        using (var reused = await LabelApi.Print(admin, jobId, (article.Id, 3)))
        {
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
            bodies.Add(await reused.Content.ReadAsStringAsync());
        }

        using (var refused = await LabelApi.Print(admin, Guid.NewGuid(), (Guid.NewGuid(), 1)))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            bodies.Add(await refused.Content.ReadAsStringAsync());
        }

        bodies.Add(WebPubSubLabelRelay.Doorbell(jobId));

        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain(ActorOid, body);
            Assert.DoesNotContain(ActorName, body);
            Assert.DoesNotContain(ActorUsername, body);
        });
    }

    [Fact]
    public async Task JobDocumentAndDoorbell_CarryNoUserDataNoNamesNoEans()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = Bearer(factory.CreateClient(), factory, Actor);
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var name = "Privacy Etikett " + Guid.NewGuid().ToString("N");
        var ean = ArticleApi.NewEan();
        var articleId = await CreateNamedArticle(admin, seed, name, ean);
        var jobId = Guid.NewGuid();

        var print = LabelApi.Print(admin, jobId, (articleId, 2));
        await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);
        using var fetch = await LabelApi.Fetch(connector, jobId);
        Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        var document = await LabelApi.ReadGzipDocument(fetch);
        var raw = document.GetRawText();

        // The document is the format block and the labels; each label is its copies and its image, nothing else.
        Assert.Equal(new[] { "format", "labels" }, document.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(new[] { "dpi", "heightMm", "widthMm" }, document.GetProperty("format").EnumerateObject().Select(p => p.Name).Order());
        foreach (var label in document.GetProperty("labels").EnumerateArray())
        {
            Assert.Equal(new[] { "copies", "image" }, label.EnumerateObject().Select(p => p.Name).Order());
        }

        Assert.DoesNotContain(name, raw);
        Assert.DoesNotContain(ean, raw);
        Assert.DoesNotContain(ActorOid, raw);
        Assert.DoesNotContain(ActorName, raw);
        Assert.DoesNotContain(ActorUsername, raw);

        // The doorbell is exactly {"jobId":"…"}.
        using var doorbell = JsonDocument.Parse(WebPubSubLabelRelay.Doorbell(jobId));
        Assert.Equal(new[] { "jobId" }, doorbell.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(jobId.ToString("D"), doorbell.RootElement.GetProperty("jobId").GetString());

        using (var sent = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var printed = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal(HttpStatusCode.OK, printed.StatusCode);
    }

    [Fact]
    public async Task ActorOid_IsPurgedWithTheJobRow_After24Hours()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = Bearer(factory.CreateClient(), factory, Actor);
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var oldJob = Guid.NewGuid();
        var firstPrint = LabelApi.Print(admin, oldJob, (article.Id, 1));
        await api.WaitForStatus(oldJob, LabelPrintStatus.Pending, firstPrint);
        Assert.Equal(1, await api.Articles.Scalar<int>("SELECT COUNT(*) FROM LabelPrintJobs WHERE ActorId = @oid", ("@oid", ActorOid)));

        // Older than 24 h: the next insert purges the row, and with it the actor's id.
        factory.Time.Advance(TimeSpan.FromSeconds(6));
        using (var expired = await firstPrint.WaitAsync(LabelApi.Patience))
        {
            Assert.Equal(HttpStatusCode.OK, expired.StatusCode);
        }

        factory.Time.Advance(TimeSpan.FromHours(24));
        var freshJob = Guid.NewGuid();
        var secondPrint = LabelApi.Print(admin, freshJob, (article.Id, 1));
        await api.WaitForStatus(freshJob, LabelPrintStatus.Pending, secondPrint);

        Assert.Equal(0, await api.JobRowCount(oldJob));
        Assert.Equal(0, await api.Articles.Scalar<int>("SELECT COUNT(*) FROM LabelPrintJobs WHERE Id = @id", ("@id", oldJob)));
        Assert.Equal(1, await api.Articles.Scalar<int>("SELECT COUNT(*) FROM LabelPrintJobs WHERE ActorId = @oid AND Id = @id", ("@oid", ActorOid), ("@id", freshJob)));

        using (var fetch = await LabelApi.Fetch(connector, freshJob))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await LabelApi.Result(connector, freshJob, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var done = await secondPrint.WaitAsync(LabelApi.Patience);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
    }

    [Fact]
    public async Task ServiceLogs_CarryArticleIds_ButNoNamesNoEans_AndTheActorOnlyInTheLabelPrintLine()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var seedAdmin = factory.CreateClientAs(Caller.Admin);
        var seed = await api.SeedMasterData(seedAdmin);
        var name = "Etikett Logtest " + Guid.NewGuid().ToString("N");
        var ean = ArticleApi.NewEan();
        var articleId = await CreateNamedArticle(seedAdmin, seed, name, ean);

        using var capture = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var admin = Bearer(capture.CreateClient(), factory, Actor);
        using var connector = Bearer(capture.CreateClient(), factory, TestJwt.For(Caller.LabelConnector));
        var jobId = Guid.NewGuid();

        // A sent job, a refused job (unknown article), a reused jobId and a second fetch: every path logs.
        var body = await api.PrintAndSend(admin, connector, jobId, (articleId, 2));
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        using (var refused = await LabelApi.Print(admin, Guid.NewGuid(), (Guid.NewGuid(), 1)))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        using (var reused = await LabelApi.Print(admin, jobId, (articleId, 5)))
        {
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        }

        using (var gone = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
        }

        var lines = logs.Entries.Where(entry => entry.Category == LogCategory).Select(entry => entry.Text).ToList();
        Assert.Contains(lines, line => line.StartsWith("LabelPrint ", StringComparison.Ordinal) && line.Contains(articleId.ToString()));
        Assert.Contains(lines, line => line.StartsWith("LabelPrintResult ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("LabelPrintFetch ", StringComparison.Ordinal));

        Assert.All(lines, line =>
        {
            Assert.DoesNotContain(name, line);
            Assert.DoesNotContain(ean, line);
            Assert.DoesNotContain(ActorName, line);
            Assert.DoesNotContain(ActorUsername, line);
        });

        // The actor's id is logged by the print line only (the operational audit trail), nowhere else in the label logs.
        var withActor = lines.Where(line => line.Contains(ActorOid)).ToList();
        Assert.Single(withActor);
        Assert.StartsWith("LabelPrint ", withActor[0], StringComparison.Ordinal);
    }
}
