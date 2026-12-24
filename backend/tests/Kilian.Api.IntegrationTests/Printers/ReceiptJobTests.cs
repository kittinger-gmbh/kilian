using System.Net;
using Microsoft.AspNetCore.Http;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Labels;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// Receipt jobs in the print job path of feature 011 (feature 012, T015; research R12, contracts/connector.md): the job of
/// <see cref="PrintJobService.PrintReceiptAsync"/> is stored with <c>Kind</c> Receipt and its document, fetched only by its printer's
/// installation, refused for a printer of another type or an unavailable one (no row), and its outcome is awaited as for labels.
/// There is no HTTP endpoint for receipt printing yet, so the tests call the service through the host's service provider.
/// </summary>
public sealed class ReceiptJobTests : IDisposable
{
    private const string JobsUrl = "/api/printer-connector/jobs";
    private const string DocumentName = "KILIAN 0197c1a0 B 2026-000042 Kassa 1";

    private static readonly byte[] PageOne = [(byte)'P', (byte)'4', (byte)'\n', 1, 2, 3];
    private static readonly byte[] PageTwo = [(byte)'P', (byte)'4', (byte)'\n', 4, 5, 6];

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _printers;

    public ReceiptJobTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private async Task<SeededPrinter> ConnectedPrinter(string name, PrinterModel model, PrinterReportedStatus status = PrinterReportedStatus.Ready)
    {
        var printer = await _printers.SeedPrinter(name, model: model);
        _printers.SetConnected(printer.Id, true);
        await _printers.ReportState(printer, status);
        return printer;
    }

    private Task<ReceiptPrintResult> PrintReceipt(Guid jobId, Guid printerId)
    {
        // A scope per print, like a request: the print waits on its own database context.
        return Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<PrintJobService>();
            return await service.PrintReceiptAsync(jobId, printerId, [PageOne, PageTwo], DocumentName, "actor", CancellationToken.None);
        });
    }

    private async Task<(PrintJobKind Kind, byte[]? Document, LabelPrintStatus Status, Guid? PrinterId)?> Row(Guid jobId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var row = await db.PrintJobs.AsNoTracking().Where(job => job.Id == jobId)
            .Select(job => new { job.Kind, job.Document, job.Status, job.PrinterId })
            .FirstOrDefaultAsync();
        return row is null ? null : (row.Kind, row.Document, row.Status, row.PrinterId);
    }

    private async Task WaitForPending(Guid jobId, Task<ReceiptPrintResult> print)
    {
        var deadline = DateTime.UtcNow + LabelApi.Patience;
        while (true)
        {
            if (print.IsCompleted)
            {
                var early = await print;
                Assert.Fail($"The print completed ({early.Outcome}/{early.Refusal?.Code}) before job {jobId} was pending.");
            }

            if ((await Row(jobId))?.Status == LabelPrintStatus.Pending)
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Job {jobId} was not stored in time.");
            await Task.Delay(50);
        }
    }

    private static async Task<HttpResponseMessage> Send(HttpClient connector, Guid jobId, string json)
    {
        var response = await connector.PostAsync($"{JobsUrl}/{jobId}/result", ArticleApi.Json(json));
        return response;
    }

    // ------------------------------------------------------------------ store and fetch

    [Fact]
    public async Task ReceiptJob_IsStoredWithKindReceiptAndDocument_AndFetchedByItsPrintersInstallation()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var jobId = Guid.NewGuid();

        var print = PrintReceipt(jobId, printer.Id);
        await WaitForPending(jobId, print);

        var row = await Row(jobId);
        Assert.Equal(PrintJobKind.Receipt, row!.Value.Kind);
        Assert.NotNull(row.Value.Document);
        Assert.Equal(printer.Id, row.Value.PrinterId);

        using var connector = _printers.ConnectorClient(printer);
        using var fetch = await connector.GetAsync($"{JobsUrl}/{jobId}");
        Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        Assert.Equal("gzip", fetch.Content.Headers.ContentEncoding.Single());
        var document = await LabelApi.ReadGzipDocument(fetch);
        Assert.Equal("receipt", document.GetProperty("kind").GetString());
        Assert.Equal(DocumentName, document.GetProperty("documentName").GetString());
        var pages = document.GetProperty("pages").EnumerateArray().Select(page => Convert.FromBase64String(page.GetString()!)).ToList();
        Assert.Equal(2, pages.Count);
        Assert.Equal(PageOne, pages[0]);
        Assert.Equal(PageTwo, pages[1]);
        Assert.False(document.TryGetProperty("labels", out _));

        using (var sent = await Send(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        var result = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal("sent", result.Outcome);
        Assert.Null(result.Refusal);
    }

    [Fact]
    public async Task ReceiptJob_FetchedByAnotherPrintersInstallation_Returns410_AndStaysPending()
    {
        var target = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var other = await ConnectedPrinter("Lager", PrinterModel.LW450);
        var jobId = Guid.NewGuid();
        var print = PrintReceipt(jobId, target.Id);
        await WaitForPending(jobId, print);

        using (var otherConnector = _printers.ConnectorClient(other))
        using (var fetch = await otherConnector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode);
        }

        Assert.Equal(LabelPrintStatus.Pending, (await Row(jobId))!.Value.Status);

        // Finish through its own printer so the print ends.
        using var connector = _printers.ConnectorClient(target);
        using (var fetch = await connector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var sent = await Send(connector, jobId, "{\"outcome\":\"sent\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        }

        Assert.Equal("sent", (await print.WaitAsync(LabelApi.Patience)).Outcome);
    }

    [Fact]
    public async Task ReceiptJob_RingsOnlyItsPrinter()
    {
        var target = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var other = await ConnectedPrinter("Zweiter", PrinterModel.TSP143);
        var jobId = Guid.NewGuid();
        var print = PrintReceipt(jobId, target.Id);
        await WaitForPending(jobId, print);

        var relay = (TestLabelRelay)_factory.Services.GetRequiredService<ILabelRelay>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!relay.RingsFor(target.Id).Contains(jobId) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.Contains(jobId, relay.RingsFor(target.Id));
        Assert.Empty(relay.RingsFor(other.Id));

        // Let the job expire so the print ends.
        _factory.Time.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal("failed", (await print.WaitAsync(LabelApi.Patience)).Outcome);
    }

    // ------------------------------------------------------------------ refusals

    [Fact]
    public async Task LabelPrinter_IsRefusedWithNotReceiptPrinter_AndNoRow()
    {
        var printer = await ConnectedPrinter("Etiketten", PrinterModel.LW450);
        var jobId = Guid.NewGuid();

        var result = await PrintReceipt(jobId, printer.Id).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(result.Outcome);
        Assert.Equal(StatusCodes.Status409Conflict, result.Refusal!.StatusCode);
        Assert.Equal("notReceiptPrinter", result.Refusal.Code);
        Assert.Null(await Row(jobId));
    }

    [Fact]
    public async Task UnknownPrinter_IsRefusedWithPrinterNotFound_AndNoRow()
    {
        var jobId = Guid.NewGuid();

        var result = await PrintReceipt(jobId, Guid.NewGuid()).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("printerNotFound", result.Refusal!.Code);
        Assert.Null(await Row(jobId));
    }

    [Theory]
    [InlineData(PrinterReportedStatus.SwitchedOff, "switchedOff")]
    public async Task ReportedUnavailable_IsRefusedWithPrinterUnavailable_AndNoRow(PrinterReportedStatus status, string effective)
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143, status);
        var jobId = Guid.NewGuid();

        var result = await PrintReceipt(jobId, printer.Id).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("printerUnavailable", result.Refusal!.Code);
        Assert.Equal(effective, result.Refusal.PrinterStatus);
        Assert.Null(await Row(jobId));
    }

    [Fact]
    public async Task NotConnectedPrinter_IsRefusedWithPrinterUnavailable_AndNoRow()
    {
        var printer = await _printers.SeedPrinter("Bondrucker", model: PrinterModel.TSP143);
        var jobId = Guid.NewGuid();

        var result = await PrintReceipt(jobId, printer.Id).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("printerUnavailable", result.Refusal!.Code);
        Assert.Equal("notConnected", result.Refusal.PrinterStatus);
        Assert.Null(await Row(jobId));
    }

    // ------------------------------------------------------------------ outcomes

    [Fact]
    public async Task ConnectorFailure_IsTheOutcomeFailedWithItsReason()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var jobId = Guid.NewGuid();
        var print = PrintReceipt(jobId, printer.Id);
        await WaitForPending(jobId, print);

        using var connector = _printers.ConnectorClient(printer);
        using (var fetch = await connector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        using (var failed = await Send(connector, jobId, "{\"outcome\":\"failed\",\"reason\":\"paperOut\"}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, failed.StatusCode);
        }

        var result = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal("failed", result.Outcome);
        Assert.Equal("paperOut", result.Reason);
    }

    [Fact]
    public async Task NoFetchWithinTheFetchTimeout_IsFailedNotReached()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var jobId = Guid.NewGuid();
        var print = PrintReceipt(jobId, printer.Id);
        await WaitForPending(jobId, print);

        _factory.Time.Advance(TimeSpan.FromSeconds(6));

        var result = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal("failed", result.Outcome);
        Assert.Equal("notReached", result.Reason);
        Assert.Equal(LabelPrintStatus.Expired, (await Row(jobId))!.Value.Status);
    }

    [Fact]
    public async Task NoResultWithinTheResultTimeout_IsUnknown_AndALateResultIsStillRecorded()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var jobId = Guid.NewGuid();
        var print = PrintReceipt(jobId, printer.Id);
        await WaitForPending(jobId, print);

        using var connector = _printers.ConnectorClient(printer);
        using (var fetch = await connector.GetAsync($"{JobsUrl}/{jobId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetch.StatusCode);
        }

        _factory.Time.Advance(TimeSpan.FromSeconds(21));

        var result = await print.WaitAsync(LabelApi.Patience);
        Assert.Equal("unknown", result.Outcome);

        using var late = await Send(connector, jobId, "{\"outcome\":\"sent\"}");
        Assert.Equal(HttpStatusCode.NoContent, late.StatusCode);
        Assert.Equal(LabelPrintStatus.Sent, (await Row(jobId))!.Value.Status);
    }
}
