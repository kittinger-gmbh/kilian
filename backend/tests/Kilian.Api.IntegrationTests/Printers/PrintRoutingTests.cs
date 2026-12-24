using System.Net;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Labels;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// Printing to a selected printer (feature 011, US2, T050; research R7, contracts/openapi.yaml <c>LabelPrintRequest</c> and
/// <c>LabelPrintRefusal</c>). The refusals of an unknown or unavailable printer, the job of a printer and its routing (ring, row, log),
/// and the connector endpoints of one printer, which accept only that printer's jobs.
/// </summary>
public sealed class PrintRoutingTests : IDisposable
{
    private const string JobsUrl = "/api/printer-connector/jobs";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _printers;
    private readonly LabelApi _labels;

    public PrintRoutingTests()
    {
        _printers = new PrinterApi(_factory);
        _labels = new LabelApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    /// <summary>A printer that is connected and has reported <paramref name="status"/>: available for prints when the status is available.</summary>
    private async Task<SeededPrinter> ConnectedPrinter(string name, PrinterReportedStatus status = PrinterReportedStatus.Ready)
    {
        var printer = await _printers.SeedPrinter(name);
        _printers.SetConnected(printer.Id, true);
        await _printers.ReportState(printer, status);
        return printer;
    }

    /// <summary>An article with one EAN (or the given EANs; none for an article without EAN).</summary>
    private async Task<LabelApi.Article> Article(string[]? eans = null)
    {
        var admin = Admin();
        var seed = await _labels.SeedMasterData(admin);
        return await _labels.CreateArticle(admin, seed, eans);
    }

    private TestLabelRelay Relay() =>
        _factory.Services.GetRequiredService<ILabelRelay>() as TestLabelRelay
        ?? throw new InvalidOperationException("The printer tests need the test label relay.");

    /// <summary>Polls until the condition holds or five seconds have passed (the ring follows the insert of the job a little later).</summary>
    private static async Task<bool> WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(50);
        }

        return true;
    }

    /// <summary>
    /// The answer of a refused print: a refusal comes at once. A print that is accepted waits for a connector instead, so it fails here
    /// after five seconds with that reason, not after the full patience.
    /// </summary>
    private static async Task<HttpResponseMessage> AwaitRefusal(Task<HttpResponseMessage> print)
    {
        var finished = await Task.WhenAny(print, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(finished == print, "The print was accepted and waits for a connector; it should have been refused at once.");
        return await print;
    }

    private static async Task AssertUnavailable(HttpResponseMessage response, string printerStatus)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await LabelApi.ReadJson(response);
        Assert.Equal("printerUnavailable", problem.GetProperty("code").GetString());
        Assert.Equal(printerStatus, problem.GetProperty("printerStatus").GetString());
    }

    // ------------------------------------------------------------------ refusals (POST /api/label-prints)

    [Fact]
    public async Task UnknownPrinter_Returns404PrinterNotFound_BeforeTheArticleChecks()
    {
        // The article has no EAN: if the article were checked first, the answer would be noEan (409).
        var article = await Article(eans: []);

        using var response = await AwaitRefusal(LabelApi.PrintFor(Admin(), Guid.NewGuid(), Guid.NewGuid(), (article.Id, 1)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("printerNotFound", (await LabelApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task NotConnectedPrinter_Returns409PrinterUnavailable_WithPrinterStatusNotConnected()
    {
        var printer = await _printers.SeedPrinter("Lager");
        var article = await Article();

        using var response = await AwaitRefusal(LabelApi.PrintFor(Admin(), printer.Id, Guid.NewGuid(), (article.Id, 1)));

        await AssertUnavailable(response, "notConnected");
    }

    [Fact]
    public async Task NotSetUpPrinter_Returns409PrinterUnavailable_WithPrinterStatusNotSetUp()
    {
        var printer = await _printers.SeedPrinter("Neu", withCertificate: false);
        var article = await Article();

        using var response = await AwaitRefusal(LabelApi.PrintFor(Admin(), printer.Id, Guid.NewGuid(), (article.Id, 1)));

        await AssertUnavailable(response, "notSetUp");
    }

    [Fact]
    public async Task SwitchedOffPrinter_Returns409PrinterUnavailable_WithPrinterStatusSwitchedOff()
    {
        var printer = await ConnectedPrinter("Theke", PrinterReportedStatus.SwitchedOff);
        var article = await Article();

        using var response = await AwaitRefusal(LabelApi.PrintFor(Admin(), printer.Id, Guid.NewGuid(), (article.Id, 1)));

        await AssertUnavailable(response, "switchedOff");
    }

    /// <summary>
    /// A receipt printer (TSP143) that is connected and ready is still refused by the type check first: label prints never reach a
    /// "Bondrucker" (feature 012 FR-042, T032). Regression guard for feature 011's <c>CheckPrinterAsync</c>.
    /// </summary>
    [Fact]
    public async Task ReceiptPrinter_Returns409NotLabelPrinter_EvenWhenConnectedAndReady_AndNoRow()
    {
        var printer = await _printers.SeedPrinter("Bondrucker", model: PrinterModel.TSP143);
        _printers.SetConnected(printer.Id, true);
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        var article = await Article();
        var jobId = Guid.NewGuid();

        using var response = await AwaitRefusal(LabelApi.PrintFor(Admin(), printer.Id, jobId, (article.Id, 1)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notLabelPrinter", (await LabelApi.ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(0, await _labels.JobRowCount(jobId));
    }

    // ------------------------------------------------------------------ accepted statuses

    [Theory]
    [InlineData(PrinterReportedStatus.Ready)]
    [InlineData(PrinterReportedStatus.Paused)]
    [InlineData(PrinterReportedStatus.NoLabels)]
    [InlineData(PrinterReportedStatus.Error)]
    public async Task AvailablePrinter_AcceptsThePrint_AndTheJobRunsThroughItsOwnConnector(PrinterReportedStatus status)
    {
        var printer = await ConnectedPrinter("Theke", status);
        var admin = Admin();
        var article = await Article();
        var jobId = Guid.NewGuid();

        var print = LabelApi.PrintFor(admin, printer.Id, jobId, (article.Id, 1));
        await _labels.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        using var connector = _printers.ConnectorClient(printer);
        using (var fetch = await connector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await connector.PostAsync($"{JobsUrl}/{jobId}/result", ArticleApi.Json("{\"outcome\":\"sent\"}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var response = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("sent", (await LabelApi.ReadJson(response)).GetProperty("outcome").GetString());
    }

    // ------------------------------------------------------------------ routing: row, ring

    [Fact]
    public async Task PrintedJob_StoresItsPrinterId_AndRingsOnlyThatPrinter()
    {
        var target = await ConnectedPrinter("Theke");
        var other = await ConnectedPrinter("Lager");
        var admin = Admin();
        var article = await Article();
        var jobId = Guid.NewGuid();

        var print = LabelApi.PrintFor(admin, target.Id, jobId, (article.Id, 1));
        await _labels.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        Assert.True(await WaitUntil(() => Relay().RingsFor(target.Id).Contains(jobId)), "The job was not rung to the printer it was sent to.");
        Assert.Empty(Relay().RingsFor(other.Id));

        using var connector = _printers.ConnectorClient(target);
        using (var fetch = await connector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await connector.PostAsync($"{JobsUrl}/{jobId}/result", ArticleApi.Json("{\"outcome\":\"sent\"}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var response = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = await _labels.Job(jobId);
        Assert.NotNull(row);
        Assert.Equal(target.Id, row.PrinterId);
    }

    // ------------------------------------------------------------------ connector: only the printer of the job

    [Fact]
    public async Task FetchOfAnotherPrintersJob_Returns410_AndTheJobStaysPending()
    {
        var target = await ConnectedPrinter("Theke");
        var other = await ConnectedPrinter("Lager");
        var article = await Article();
        var jobId = Guid.NewGuid();

        var print = LabelApi.PrintFor(Admin(), target.Id, jobId, (article.Id, 1));
        await _labels.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        using var otherConnector = _printers.ConnectorClient(other);
        using var fetch = await otherConnector.GetAsync($"{JobsUrl}/{jobId}");

        Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode);
        Assert.Equal((byte)LabelPrintStatus.Pending, (await _labels.Job(jobId))!.Status);
    }

    [Fact]
    public async Task ResultOfAnotherPrintersJob_Returns409_AndTheJobStaysFetched()
    {
        var target = await ConnectedPrinter("Theke");
        var other = await ConnectedPrinter("Lager");
        var article = await Article();
        var jobId = Guid.NewGuid();
        var print = LabelApi.PrintFor(Admin(), target.Id, jobId, (article.Id, 1));
        await _labels.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        using var targetConnector = _printers.ConnectorClient(target);
        using (var fetch = await targetConnector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using var otherConnector = _printers.ConnectorClient(other);
        using (var foreign = await otherConnector.PostAsync($"{JobsUrl}/{jobId}/result", ArticleApi.Json("{\"outcome\":\"sent\"}")))
        {
            Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);
        }

        Assert.Equal((byte)LabelPrintStatus.Fetched, (await _labels.Job(jobId))!.Status);

        // Finish the job through its own printer, so the print request ends.
        using (var sent = await targetConnector.PostAsync($"{JobsUrl}/{jobId}/result", ArticleApi.Json("{\"outcome\":\"sent\"}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        using var response = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal("sent", (await LabelApi.ReadJson(response)).GetProperty("outcome").GetString());
    }
}
