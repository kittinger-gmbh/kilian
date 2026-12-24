using System.IO.Compression;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Printers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Labels;

/// <summary>A refused print: the HTTP status, the error <c>code</c> and, for <c>printerUnavailable</c>, the effective printer status.</summary>
public sealed record PrinterRefusal(int StatusCode, string Code, string? PrinterStatus = null);

/// <summary>The result of <see cref="PrintJobService.PrintReceiptAsync"/>: either <see cref="Refusal"/> (nothing stored) or the outcome of the job.</summary>
public sealed record ReceiptPrintResult(string? Outcome, string? Reason, PrinterRefusal? Refusal)
{
    public static ReceiptPrintResult Refused(PrinterRefusal refusal) => new(null, null, refusal);
}

/// <summary>
/// Storage, doorbell and outcome waiting of print jobs of <see cref="PrintJobKind.Labels"/> and <see cref="PrintJobKind.Receipt"/>
/// (features 006, 011, 012). Every status transition is one conditional update (<c>UPDATE … WHERE Status = @from</c>), so the first of two
/// racing transitions wins and the other matches no row. KILIAN polls the row by primary key every 250 ms.
/// </summary>
public sealed class PrintJobService(
    KilianDbContext db,
    ILabelRelay relay,
    PrinterPresence presence,
    TimeProvider time,
    IOptions<LabelPrintingOptions> options,
    ILoggerFactory loggers)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private readonly ILogger _logger = loggers.CreateLogger("Kilian.Api.Labels");
    private readonly LabelPrintingOptions _options = options.Value;

    // ------------------------------------------------------------------ printer checks

    /// <summary>
    /// The refusal for a print to <paramref name="printerId"/>, or <c>null</c> when it may be used: <c>printerNotFound</c> (404), a printer
    /// of another type than <paramref name="type"/> (409 <c>notLabelPrinter</c> / <c>notReceiptPrinter</c>), <c>printerUnavailable</c>
    /// (409, with the effective status).
    /// </summary>
    public async Task<PrinterRefusal?> CheckPrinterAsync(Guid printerId, PrinterType type, CancellationToken cancellationToken)
    {
        var printer = await db.Printers.AsNoTracking()
            .Where(p => p.Id == printerId)
            .Select(p => new { p.Model, HasCertificate = p.CertificateDer != null })
            .FirstOrDefaultAsync(cancellationToken);
        if (printer is null)
        {
            return new PrinterRefusal(StatusCodes.Status404NotFound, "printerNotFound");
        }

        if (PrinterModels.TypeOf(printer.Model) != type)
        {
            return new PrinterRefusal(
                StatusCodes.Status409Conflict,
                type == PrinterType.Label ? "notLabelPrinter" : "notReceiptPrinter");
        }

        var reportedState = await db.PrinterStates.AsNoTracking()
            .Where(state => state.PrinterId == printerId)
            .Select(state => new { state.Status, state.ReportedAt })
            .FirstOrDefaultAsync(cancellationToken);
        var reported = reportedState?.ReportedAt is null ? null : reportedState.Status;
        var connected = printer.HasCertificate && await presence.IsConnectedAsync(printerId, cancellationToken);
        var effective = PrinterStatus.Effective(printer.HasCertificate, connected, reported);
        return PrinterStatus.IsAvailable(effective)
            ? null
            : new PrinterRefusal(StatusCodes.Status409Conflict, "printerUnavailable", PrinterResponseValues.StatusName(effective));
    }

    // ------------------------------------------------------------------ receipts

    /// <summary>
    /// Prints a receipt: checks the printer (<c>printerNotFound</c>, <c>notReceiptPrinter</c>, <c>printerUnavailable</c>, nothing stored
    /// then), stores the job with the gzip job document, rings that printer's connector and waits for the outcome (<c>sent</c>,
    /// <c>failed</c> with a reason, <c>unknown</c>). A second call with the same <paramref name="jobId"/> waits on the stored job.
    /// </summary>
    public async Task<ReceiptPrintResult> PrintReceiptAsync(
        Guid jobId,
        Guid printerId,
        IReadOnlyList<byte[]> pages,
        string documentName,
        string actorId,
        CancellationToken cancellationToken)
    {
        if (await CheckPrinterAsync(printerId, PrinterType.Receipt, cancellationToken) is { } refusal)
        {
            _logger.LogInformation("ReceiptPrintRefused {JobId} {Code}", jobId, refusal.Code);
            return ReceiptPrintResult.Refused(refusal);
        }

        var existing = await ExistingAsync(jobId, cancellationToken);
        if (existing is null)
        {
            var inserted = await StoreAsync(
                new PrintJob
                {
                    Id = jobId,
                    Kind = PrintJobKind.Receipt,
                    PrinterId = printerId,
                    ActorId = actorId,
                    Document = ReceiptJobDocument.ToGzip(pages, documentName),
                },
                cancellationToken);
            existing = inserted ? null : await ExistingAsync(jobId, cancellationToken);
        }

        if (existing is not null && (existing.Kind != PrintJobKind.Receipt || existing.PrinterId != printerId))
        {
            return ReceiptPrintResult.Refused(new PrinterRefusal(StatusCodes.Status409Conflict, "jobIdReused"));
        }

        var (outcome, reason) = await AwaitOutcomeAsync(jobId, cancellationToken);
        _logger.LogInformation("ReceiptPrint {JobId} PrinterId={PrinterId} {Outcome} {Reason} UserOid={UserOid}", jobId, printerId, outcome, reason ?? "-", actorId);
        return new ReceiptPrintResult(outcome, reason, null);
    }

    // ------------------------------------------------------------------ storage and doorbell

    /// <summary>The stored job with this id, or <c>null</c>.</summary>
    public Task<PrintJob?> ExistingAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.PrintJobs.AsNoTracking().Where(job => job.Id == jobId).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Stores the (pending) job after removing rows older than 24 h, and rings its printer. <c>false</c> when a parallel request with the
    /// same id inserted first (nothing is rung then). Sets <see cref="PrintJob.CreatedAt"/> and the status.
    /// </summary>
    public async Task<bool> StoreAsync(PrintJob job, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        job.CreatedAt = now;
        job.Status = LabelPrintStatus.Pending;

        // Operational data only: rows older than 24 h are removed before each insert (no background job).
        await db.PrintJobs.Where(row => row.CreatedAt < now - Retention).ExecuteDeleteAsync(cancellationToken);

        db.PrintJobs.Add(job);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }
        catch (DbUpdateException)
        {
            // A parallel request with the same jobId inserted first: wait on that job instead.
            db.ChangeTracker.Clear();
            if (await ExistingAsync(job.Id, cancellationToken) is null)
            {
                throw;
            }

            return false;
        }

        await RingAsync(job.PrinterId!.Value, job.Id, cancellationToken);
        return true;
    }

    private async Task RingAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken)
    {
        bool online;
        try
        {
            online = await relay.IsConnectedAsync(printerId, cancellationToken);
            if (online)
            {
                await relay.RingJobAsync(printerId, jobId, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "LabelPrint {JobId} relay failed", jobId);
            online = false;
        }

        if (!online)
        {
            await db.PrintJobs
                .Where(job => job.Id == jobId && job.Status == LabelPrintStatus.Pending)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(job => job.Status, LabelPrintStatus.Failed)
                        .SetProperty(job => job.Reason, "printerOffline")
                        .SetProperty(job => job.CompletedAt, time.GetUtcNow()),
                    cancellationToken);
        }
    }

    /// <summary>Waits for the outcome of a stored job: <c>sent</c>, <c>failed</c> (reason), or <c>unknown</c> (no result within the result timeout).</summary>
    public async Task<(string Outcome, string? Reason)> AwaitOutcomeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        while (true)
        {
            var row = await db.PrintJobs.AsNoTracking()
                .Where(job => job.Id == jobId)
                .Select(job => new { job.Status, job.Reason, job.CreatedAt, job.FetchedAt })
                .FirstOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                // Purged while waiting: nothing is known about it any more.
                return ("failed", "notReached");
            }

            var now = time.GetUtcNow();
            switch (row.Status)
            {
                case LabelPrintStatus.Sent:
                    return ("sent", null);
                case LabelPrintStatus.Failed:
                    return ("failed", row.Reason ?? "printerError");
                case LabelPrintStatus.Expired:
                    return ("failed", "notReached");
                case LabelPrintStatus.Pending when now >= row.CreatedAt + _options.FetchTimeout:
                    var expired = await db.PrintJobs
                        .Where(job => job.Id == jobId && job.Status == LabelPrintStatus.Pending)
                        .ExecuteUpdateAsync(
                            set => set
                                .SetProperty(job => job.Status, LabelPrintStatus.Expired)
                                .SetProperty(job => job.Reason, "notReached")
                                .SetProperty(job => job.CompletedAt, now),
                            cancellationToken);
                    if (expired == 1)
                    {
                        return ("failed", "notReached");
                    }

                    // The connector fetched in the meantime: read the row again and wait for its result.
                    continue;
                case LabelPrintStatus.Fetched when row.FetchedAt is { } fetchedAt && now >= fetchedAt + _options.ResultTimeout:
                    return ("unknown", null);
            }

            await Task.Delay(PollInterval, cancellationToken);
        }
    }

    // ------------------------------------------------------------------ connector

    /// <summary>
    /// <c>Pending → Fetched</c>: the job document (gzip), or <c>null</c> (410) when this fetch did not win the transition: already
    /// fetched, expired, completed, purged, unknown, or a job of another printer than <paramref name="printerId"/> (not revealed).
    /// Labels are rendered from the snapshot; a receipt returns its stored document.
    /// </summary>
    public async Task<byte[]?> FetchAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var notBefore = now - _options.FetchTimeout;
        var won = await db.PrintJobs
            .Where(job => job.Id == jobId && job.PrinterId == printerId && job.Status == LabelPrintStatus.Pending && job.CreatedAt > notBefore)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(job => job.Status, LabelPrintStatus.Fetched)
                    .SetProperty(job => job.FetchedAt, now),
                cancellationToken);
        if (won != 1)
        {
            _logger.LogInformation("LabelPrintFetch {JobId} PrinterId={PrinterId} gone", jobId, printerId);
            return null;
        }

        var row = await db.PrintJobs.AsNoTracking()
            .Where(job => job.Id == jobId)
            .Select(job => new { job.Kind, job.Items, job.Document })
            .FirstAsync(cancellationToken);
        if (row.Kind == PrintJobKind.Receipt)
        {
            _logger.LogInformation("ReceiptPrintFetch {JobId} PrinterId={PrinterId} fetched", jobId, printerId);
            return row.Document!;
        }

        var snapshot = JsonSerializer.Deserialize<List<LabelSnapshotItem>>(row.Items!, LabelPrintService.SnapshotJson) ?? [];
        var entries = snapshot
            .Select(item => new LabelJobEntry(item.Count, LabelRenderer.Render(item.Ean, item.Price).ToPbm()))
            .ToList();
        _logger.LogInformation("LabelPrintFetch {JobId} PrinterId={PrinterId} fetched {ArticleCount}", jobId, printerId, entries.Count);
        return LabelJobDocument.ToGzip(entries);
    }

    /// <summary>
    /// <c>Fetched → Sent | Failed</c>, or <c>Pending → Failed</c> when the connector refuses the job by printer status without fetching it.
    /// <c>false</c> (409) when the job is in neither state or belongs to another printer than <paramref name="printerId"/>. A result after the print request gave up (<c>unknown</c>) is still accepted.
    /// </summary>
    public async Task<bool> ReportAsync(Guid printerId, Guid jobId, bool sent, string? reason, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        bool recorded;
        if (sent)
        {
            recorded = await db.PrintJobs
                .Where(job => job.Id == jobId && job.PrinterId == printerId && job.Status == LabelPrintStatus.Fetched)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(job => job.Status, LabelPrintStatus.Sent)
                        .SetProperty(job => job.CompletedAt, now),
                    cancellationToken) == 1;
        }
        else
        {
            recorded = await db.PrintJobs
                .Where(job => job.Id == jobId && job.PrinterId == printerId && job.Status == LabelPrintStatus.Fetched)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(job => job.Status, LabelPrintStatus.Failed)
                        .SetProperty(job => job.Reason, reason)
                        .SetProperty(job => job.CompletedAt, now),
                    cancellationToken) == 1
                || await db.PrintJobs
                    .Where(job => job.Id == jobId && job.PrinterId == printerId && job.Status == LabelPrintStatus.Pending)
                    .ExecuteUpdateAsync(
                        set => set
                            .SetProperty(job => job.Status, LabelPrintStatus.Failed)
                            .SetProperty(job => job.Reason, reason)
                            .SetProperty(job => job.CompletedAt, now),
                        cancellationToken) == 1;
        }

        _logger.LogInformation(
            "LabelPrintResult {JobId} PrinterId={PrinterId} {Outcome} {Reason} {Recorded}",
            jobId,
            printerId,
            sent ? "sent" : "failed",
            reason ?? "-",
            recorded);
        return recorded;
    }
}

/// <summary>
/// The job document of a receipt (contracts/connector.md): <c>kind</c> <c>receipt</c>, <c>pages</c> (base64 PBM, printed in order) and
/// <c>documentName</c>. Stored gzip-compressed in <see cref="PrintJob.Document"/> and served as it is.
/// </summary>
public static class ReceiptJobDocument
{
    public static byte[] ToGzip(IReadOnlyList<byte[]> pages, string documentName)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        using (var writer = new Utf8JsonWriter(gzip))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", "receipt");
            writer.WriteStartArray("pages");
            foreach (var page in pages)
            {
                writer.WriteStringValue(Convert.ToBase64String(page));
            }

            writer.WriteEndArray();
            writer.WriteString("documentName", documentName);
            writer.WriteEndObject();
        }

        return output.ToArray();
    }
}
