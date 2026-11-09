using System.Net;
using System.Text;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// The job lifecycle of a label print (feature 006, T036, data-model.md "LabelPrintStatus", research R9): <c>Pending → Fetched → Sent | Failed</c>,
/// <c>Pending → Failed</c> (refused by printer status), <c>Pending → Expired</c> after 5 s, <c>Fetched → unknown</c> after 20 s with a late
/// result still accepted, the expiry racing a fetch, the result validation, the 24 h purge, and negotiate. Every test has its own host and
/// its own fake clock (<see cref="KilianFactory.Time"/>), so time moves in one test only. The connector is played by the test.
/// </summary>
public sealed class LabelJobStateTests
{
    private static readonly string[] Reasons = ["printerPaused", "paperOut", "printerError"];

    private static async Task<HttpResponseMessage> Send(Task<HttpResponseMessage> task) => await task.WaitAsync(LabelApi.Patience);

    [Fact]
    public async Task Fetch_MovesPendingToFetched_AndReturnsTheGzipDocument()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();
        var print = LabelApi.Print(admin, jobId, (article.Id, 3));
        await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        using var fetch = await LabelApi.Fetch(connector, jobId);

        Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        Assert.Equal("gzip", Assert.Single(fetch.Content.Headers.ContentEncoding));
        var document = await LabelApi.ReadGzipDocument(fetch);
        var format = document.GetProperty("format");
        Assert.Equal(25.4, format.GetProperty("widthMm").GetDouble());
        Assert.Equal(25.4, format.GetProperty("heightMm").GetDouble());
        Assert.Equal(300, format.GetProperty("dpi").GetInt32());
        var label = Assert.Single(document.GetProperty("labels").EnumerateArray());
        Assert.Equal(3, label.GetProperty("copies").GetInt32());
        var image = Convert.FromBase64String(label.GetProperty("image").GetString()!);
        Assert.Equal("P4", Encoding.ASCII.GetString(image, 0, 2));
        var fetched = await api.Job(jobId);
        Assert.Equal((byte)LabelPrintStatus.Fetched, fetched!.Status);
        Assert.NotNull(fetched.FetchedAt);

        using (var sent = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        var sentRow = await api.Job(jobId);
        Assert.Equal((byte)LabelPrintStatus.Sent, sentRow!.Status);
        Assert.NotNull(sentRow.CompletedAt);
        using var outcome = await Send(print);
        Assert.Equal("sent", (await LabelApi.ReadJson(outcome)).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task SecondFetch_Returns410_AndPrintsNothing()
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
        using (var first = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using var second = await LabelApi.Fetch(connector, jobId);

        Assert.Equal(HttpStatusCode.Gone, second.StatusCode);
        Assert.Equal((byte)LabelPrintStatus.Fetched, (await api.Job(jobId))!.Status);
        using (var fail = await LabelApi.Result(connector, jobId, "{\"outcome\":\"failed\",\"reason\":\"printerError\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, fail.StatusCode);
        }

        using var unknown = await LabelApi.Fetch(connector, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Gone, unknown.StatusCode);
        await Send(print);
    }

    [Theory]
    [InlineData("printerPaused")]
    [InlineData("paperOut")]
    [InlineData("printerError")]
    public async Task ResultFailed_FromFetched_ReturnsFailedWithThatReason(string reason)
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
        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var result = await LabelApi.Result(connector, jobId, $"{{\"outcome\":\"failed\",\"reason\":\"{reason}\"}}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        using var outcome = await Send(print);
        var body = await LabelApi.ReadJson(outcome);
        Assert.Equal("failed", body.GetProperty("outcome").GetString());
        Assert.Equal(reason, body.GetProperty("reason").GetString());
        var row = await api.Job(jobId);
        Assert.Equal((byte)LabelPrintStatus.Failed, row!.Status);
        Assert.Equal(reason, row.Reason);
    }

    [Fact]
    public async Task ResultFailed_FromPending_WithoutFetch_ReturnsFailedWithThatReason()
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

        // The connector saw the printer status (paused) before fetching: nothing was handed over.
        using (var result = await LabelApi.Result(connector, jobId, "{\"outcome\":\"failed\",\"reason\":\"printerPaused\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        using var outcome = await Send(print);
        var body = await LabelApi.ReadJson(outcome);
        Assert.Equal("failed", body.GetProperty("outcome").GetString());
        Assert.Equal("printerPaused", body.GetProperty("reason").GetString());
        Assert.Equal((byte)LabelPrintStatus.Failed, (await api.Job(jobId))!.Status);
        using var fetch = await LabelApi.Fetch(connector, jobId);
        Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode);
    }

    [Fact]
    public async Task Result_InAnyOtherState_Returns409()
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

        // Pending and not refused by printer status: sent needs a fetch first.
        using (var early = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        }

        Assert.Equal((byte)LabelPrintStatus.Pending, (await api.Job(jobId))!.Status);
        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        // Sent is final: a second result, of either kind, is refused.
        using (var again = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        }

        using (var failed = await LabelApi.Result(connector, jobId, "{\"outcome\":\"failed\",\"reason\":\"paperOut\"}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        }

        Assert.Equal((byte)LabelPrintStatus.Sent, (await api.Job(jobId))!.Status);
        await Send(print);
    }

    [Fact]
    public async Task NotFetchedWithin5Seconds_ExpiresAsFailedNotReached()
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

        using var outcome = await Send(print);
        var body = await LabelApi.ReadJson(outcome);
        Assert.Equal("failed", body.GetProperty("outcome").GetString());
        Assert.Equal("notReached", body.GetProperty("reason").GetString());
        var row = await api.Job(jobId);
        Assert.Equal((byte)LabelPrintStatus.Expired, row!.Status);
        Assert.NotNull(row.CompletedAt);

        // A late fetch is refused: the connector prints nothing.
        using var late = await LabelApi.Fetch(connector, jobId);
        Assert.Equal(HttpStatusCode.Gone, late.StatusCode);
    }

    [Fact]
    public async Task FetchWinsTheRaceAgainstExpiry_AndTheResultIsAwaited()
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

        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        // The expiry is due, but the job is Fetched: its conditional update from Pending matches nothing, so KILIAN keeps waiting.
        factory.Time.Advance(TimeSpan.FromSeconds(6));
        var stillWaiting = await Task.WhenAny(print, Task.Delay(TimeSpan.FromSeconds(1)));
        Assert.NotSame(print, stillWaiting);
        Assert.Equal((byte)LabelPrintStatus.Fetched, (await api.Job(jobId))!.Status);

        using (var sent = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var outcome = await Send(print);
        Assert.Equal("sent", (await LabelApi.ReadJson(outcome)).GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task FetchedWithoutResultFor20Seconds_ReturnsUnknown_AndTheLateResultIsAccepted()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();
        var print = LabelApi.Print(admin, jobId, (article.Id, 2));
        await api.WaitForStatus(jobId, LabelPrintStatus.Pending, print);
        using (var fetch = await LabelApi.Fetch(connector, jobId))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        factory.Time.Advance(TimeSpan.FromSeconds(21));

        using var outcome = await Send(print);
        var body = await LabelApi.ReadJson(outcome);
        Assert.Equal("unknown", body.GetProperty("outcome").GetString());
        Assert.False(body.TryGetProperty("reason", out _));
        Assert.Equal(2, body.GetProperty("labelCount").GetInt32());
        // The row stays as it is; the connector's late result is still recorded.
        Assert.Equal((byte)LabelPrintStatus.Fetched, (await api.Job(jobId))!.Status);

        using var late = await LabelApi.Result(connector, jobId, "{\"outcome\":\"sent\"}");
        Assert.Equal(HttpStatusCode.NoContent, late.StatusCode);
        Assert.Equal((byte)LabelPrintStatus.Sent, (await api.Job(jobId))!.Status);
    }

    [Theory]
    [InlineData("{}", "outcome", "required")]
    [InlineData("{\"outcome\":\"unknown\"}", "outcome", "invalidValue")]
    [InlineData("{\"outcome\":\"failed\"}", "reason", "required")]
    [InlineData("{\"outcome\":\"failed\",\"reason\":\"meltdown\"}", "reason", "invalidValue")]
    public async Task ResultBody_IsValidated(string json, string field, string code)
    {
        using var factory = LabelApi.NewRelayFactory();
        using var connector = new LabelApi(factory).Connector();

        // Validation runs before the state check, so a job that does not exist is enough.
        using var response = await LabelApi.Result(connector, Guid.NewGuid(), json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, ArticleApi.Errors(await LabelApi.ReadJson(response), field));
    }

    [Fact]
    public async Task Purge_DeletesRowsOlderThan24Hours_BeforeEachInsert()
    {
        using var factory = LabelApi.NewRelayFactory();
        var api = new LabelApi(factory);
        using var admin = api.Admin();
        using var connector = api.Connector();
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        var old = Guid.NewGuid();
        var firstPrint = LabelApi.Print(admin, old, (article.Id, 1));
        await api.WaitForStatus(old, LabelPrintStatus.Pending, firstPrint);
        factory.Time.Advance(TimeSpan.FromSeconds(6));
        using (var expired = await Send(firstPrint))
        {
            Assert.Equal(HttpStatusCode.OK, expired.StatusCode);
        }

        Assert.Equal(1, await api.JobRowCount(old));

        factory.Time.Advance(TimeSpan.FromHours(24));
        var fresh = Guid.NewGuid();
        var secondPrint = LabelApi.Print(admin, fresh, (article.Id, 1));
        await api.WaitForStatus(fresh, LabelPrintStatus.Pending, secondPrint);

        Assert.Equal(0, await api.JobRowCount(old));
        Assert.Equal(1, await api.JobRowCount(fresh));
        using (var fetch = await LabelApi.Fetch(connector, fresh))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await LabelApi.Result(connector, fresh, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        await Send(secondPrint);
    }

    [Fact]
    public async Task Negotiate_ReturnsAUrl_ForConnectorTokensOnly()
    {
        using var factory = LabelApi.NewRelayFactory();
        using var connector = factory.CreateClientAs(Caller.LabelConnector);
        using var user = factory.CreateClientAs(Caller.User);
        using var anonymous = factory.CreateClientAs(Caller.Anonymous);

        using var negotiate = await connector.GetAsync("/api/label-connector/negotiate");
        using var asUser = await user.GetAsync("/api/label-connector/negotiate");
        using var noToken = await anonymous.GetAsync("/api/label-connector/negotiate");

        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);
        var url = (await LabelApi.ReadJson(negotiate)).GetProperty("url").GetString();
        Assert.True(Uri.TryCreate(url, UriKind.Absolute, out _));
        Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
    }
}
