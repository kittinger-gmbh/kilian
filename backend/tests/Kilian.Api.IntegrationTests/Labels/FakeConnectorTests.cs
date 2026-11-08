using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>One factory with the test-auth switch, the test relay and the in-process fake connector, for a whole test class.</summary>
public sealed class FakeConnectorFixture : IDisposable
{
    public KilianFactory Factory { get; } = LabelApi.NewFakeConnectorFactory();

    public void Dispose() => Factory.Dispose();
}

/// <summary>
/// The E2E fake label connector (feature 006, T042, research R12): the test relay rings it, it fetches and decodes the job like the real
/// connector, <c>GET /api/test/label-jobs</c> lists the decoded labels in print order, and <c>POST /api/test/label-printer</c> sets the
/// printer state. Both test endpoints exist only with the test-auth switch.
/// </summary>
public sealed class FakeConnectorTests : IClassFixture<FakeConnectorFixture>
{
    private const string JobsUrl = "/api/test/label-jobs";
    private const string PrinterUrl = "/api/test/label-printer";

    private readonly LabelApi _api;

    public FakeConnectorTests(FakeConnectorFixture fixture)
    {
        _api = new LabelApi(fixture.Factory);
        // Starting the host applies the migrations (the factory creates the database).
        _ = fixture.Factory.CreateClient();
    }

    private HttpClient Admin() => _api.Admin();

    private HttpClient Anonymous() => _api.Factory.CreateClient();

    [Fact]
    public async Task PrintedLabels_AreDecodedAndListedPerCopyInPrintOrder()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var first = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan()], sellingPrice: 9.90m);
        var second = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan()], sellingPrice: 4.50m);
        var jobId = Guid.NewGuid();

        var body = await PrintAndWait(admin, jobId, (first.Id, 3), (second.Id, 2));

        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        var labels = await RecordedLabels(jobId);
        Assert.Equal(
            new (string?, decimal)[]
            {
                (first.MainEan, 9.9m), (first.MainEan, 9.9m), (first.MainEan, 9.9m), (second.MainEan, 4.5m), (second.MainEan, 4.5m),
            },
            labels);
    }

    [Fact]
    public async Task OfflinePrinter_RefusesTheJobWithoutFetching()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan()]);
        var jobId = Guid.NewGuid();
        await SetPrinter("offline");
        try
        {
            var body = await PrintAndWait(admin, jobId, (article.Id, 1));

            Assert.Equal("failed", body.GetProperty("outcome").GetString());
            Assert.Equal("printerOffline", body.GetProperty("reason").GetString());
            Assert.Null(await FindJob(jobId));
        }
        finally
        {
            await SetPrinter("ok");
        }
    }

    [Fact]
    public async Task PausedPrinter_RefusesTheJobWithPrinterPaused()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan()]);
        var jobId = Guid.NewGuid();
        await SetPrinter("paused");
        try
        {
            var body = await PrintAndWait(admin, jobId, (article.Id, 1));

            Assert.Equal("failed", body.GetProperty("outcome").GetString());
            Assert.Equal("printerPaused", body.GetProperty("reason").GetString());
            Assert.Null(await FindJob(jobId));
        }
        finally
        {
            await SetPrinter("ok");
        }
    }

    [Fact]
    public async Task NoResult_FetchesTheJobAndGivesUnknownAfterTheResultTimeout()
    {
        var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var article = await _api.CreateArticle(admin, seed, [ArticleApi.NewEan()], sellingPrice: 9.90m);
        var jobId = Guid.NewGuid();
        await SetPrinter("noResult");
        try
        {
            var print = LabelApi.Print(admin, jobId, (article.Id, 2));
            await _api.WaitForStatus(jobId, LabelPrintStatus.Fetched, print);
            _api.Factory.Time.Advance(TimeSpan.FromSeconds(21));

            using var response = await print.WaitAsync(LabelApi.Patience);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await LabelApi.ReadJson(response);
            Assert.Equal("unknown", body.GetProperty("outcome").GetString());
            Assert.Equal(new (string?, decimal)[] { (article.MainEan, 9.9m), (article.MainEan, 9.9m) }, await RecordedLabels(jobId));
        }
        finally
        {
            await SetPrinter("ok");
        }
    }

    [Theory]
    [InlineData("E2E", null)]
    [InlineData("Development", "true")]
    public async Task TestEndpoints_AreNotAvailableWithoutTheSwitch(string environment, string? enableTestAuth)
    {
        using var factory = new KilianFactory(
            environment,
            enableTestAuth is null ? null : new Dictionary<string, string?> { ["Testing:EnableTestAuth"] = enableTestAuth });
        using var admin = factory.CreateClientAs(Caller.Admin);

        using var jobs = await admin.GetAsync(JobsUrl);
        using var printer = await admin.PostAsync(PrinterUrl, ArticleApi.Json("{\"state\":\"ok\"}"));

        Assert.Equal(HttpStatusCode.NotFound, jobs.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, printer.StatusCode);
    }

    [Fact]
    public async Task PrinterState_RejectsAnUnknownValue()
    {
        using var response = await Anonymous().PostAsync(PrinterUrl, ArticleApi.Json("{\"state\":\"burning\"}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task SetPrinter(string state)
    {
        using var response = await Anonymous().PostAsync(PrinterUrl, ArticleApi.Json($"{{\"state\":\"{state}\"}}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Prints as the admin, waits for the fake connector to report, and returns the response body.</summary>
    private static async Task<JsonElement> PrintAndWait(HttpClient admin, Guid jobId, params (Guid ArticleId, int Count)[] items)
    {
        using var response = await LabelApi.Print(admin, jobId, items).WaitAsync(LabelApi.Patience);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await LabelApi.ReadJson(response);
    }

    /// <summary>The job of <c>GET /api/test/label-jobs</c>, or null when the fake did not fetch it.</summary>
    private async Task<JsonElement?> FindJob(Guid jobId)
    {
        using var response = await Anonymous().GetAsync(JobsUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await LabelApi.ReadJson(response);
        foreach (var job in body.GetProperty("jobs").EnumerateArray())
        {
            if (job.GetProperty("jobId").GetString() == jobId.ToString())
            {
                return job;
            }
        }

        return null;
    }

    /// <summary>The labels the fake recorded for a job as (EAN, price) in print order. The fake records before it reports, so this waits for the record.</summary>
    private async Task<List<(string? Ean, decimal Price)>> RecordedLabels(Guid jobId)
    {
        var deadline = DateTime.UtcNow + LabelApi.Patience;
        JsonElement? job;
        while ((job = await FindJob(jobId)) is null)
        {
            Assert.True(DateTime.UtcNow < deadline, $"The fake connector did not record job {jobId}.");
            await Task.Delay(50);
        }

        var labels = new List<(string? Ean, decimal Price)>();
        foreach (var label in job.Value.GetProperty("labels").EnumerateArray())
        {
            labels.Add((label.GetProperty("ean").GetString(), label.GetProperty("price").GetDecimal()));
        }

        return labels;
    }
}
