using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Printers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Labels;

/// <summary>The response of <c>POST /api/label-prints</c> (contract <c>LabelPrintResult</c>). <c>Reason</c> only with <c>failed</c>.</summary>
public sealed record LabelPrintResult(
    string Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason,
    int ArticleCount,
    int LabelCount);

/// <summary>The body of <c>POST /api/printer-connector/jobs/{id}/result</c> (contract <c>ConnectorJobResult</c>); read by hand.</summary>
public sealed record ConnectorJobResult(string? Outcome, string? Reason);

/// <summary>
/// One entry of the snapshot stored in <see cref="LabelPrintJob.Items"/>: what is printed, whatever happens to the article later (FR-010).
/// An article label has an <see cref="ArticleId"/> and a <see cref="Price"/>; a customer card label (feature 015, US6) has the
/// <see cref="CustomerId"/> and no price, so its label carries the card number only.
/// </summary>
public sealed record LabelSnapshotItem(Guid? ArticleId, string Ean, decimal? Price, int Count, Guid? CustomerId = null);

/// <summary>
/// The lifecycle of a label print job (data-model.md, research R9). Every status transition is one conditional update
/// (<c>UPDATE … WHERE Status = @from</c>), so the first of two racing transitions wins and the other matches no row: the connector's fetch
/// against KILIAN's expiry, a late result against the 20 s timeout, two parallel fetches. KILIAN polls the row by primary key every 250 ms.
/// </summary>
public sealed class LabelPrintService(
    KilianDbContext db,
    ILabelRelay relay,
    PrinterPresence presence,
    TimeProvider time,
    IOptions<LabelPrintingOptions> options,
    ILoggerFactory loggers)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    private readonly ILogger _logger = loggers.CreateLogger("Kilian.Api.Labels");
    private readonly LabelPrintingOptions _options = options.Value;

    /// <summary>A checked print, ready to be stored as a job: the snapshot, the canonical hash and the counts of the response.</summary>
    private sealed record PreparedPrint(
        Guid JobId,
        Guid PrinterId,
        byte[] Hash,
        IReadOnlyList<LabelSnapshotItem> Snapshot,
        int ArticleCount,
        int LabelCount,
        string ActorId,
        string Subject);

    // ------------------------------------------------------------------ POST /api/label-prints

    /// <summary>
    /// Checks the printer (research R7: <c>printerNotFound</c>, <c>notLabelPrinter</c>, <c>printerUnavailable</c>), then the articles, stores
    /// the job (or finds the one with the same <c>jobId</c>), rings that printer's connector and waits for the outcome.
    /// </summary>
    public async Task<IResult> PrintAsync(LabelPrintRequest request, string actorId, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        if (await PrinterRefusalAsync(request.JobId, request.PrinterId, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var ids = request.Items.Select(item => item.ArticleId).ToList();
        var articles = await db.Articles.AsNoTracking()
            .Where(article => ids.Contains(article.Id))
            .Select(article => new
            {
                article.Id,
                article.SellingPrice,
                Ean = article.Eans.Where(ean => ean.IsMain).Select(ean => ean.Ean).FirstOrDefault(),
            })
            .ToDictionaryAsync(article => article.Id, cancellationToken);

        if (request.Items.FirstOrDefault(item => !articles.ContainsKey(item.ArticleId)) is { } missing)
        {
            return Refused(request.JobId, StatusCodes.Status404NotFound, "articleNotFound", missing.ArticleId);
        }

        if (request.Items.FirstOrDefault(item => articles[item.ArticleId].Ean is null) is { } withoutEan)
        {
            return Refused(request.JobId, StatusCodes.Status409Conflict, "noEan", withoutEan.ArticleId);
        }

        if (request.Items.FirstOrDefault(item => articles[item.ArticleId].SellingPrice > LabelPrice.Max) is { } tooExpensive)
        {
            return Refused(request.JobId, StatusCodes.Status409Conflict, "priceTooHigh", tooExpensive.ArticleId);
        }

        var snapshot = request.Items
            .Select(item => new LabelSnapshotItem(item.ArticleId, articles[item.ArticleId].Ean!, articles[item.ArticleId].SellingPrice, item.Count))
            .ToList();
        return await PrintPreparedAsync(
            new PreparedPrint(
                request.JobId,
                request.PrinterId,
                Hash(request.Items),
                snapshot,
                request.Items.Count,
                request.Items.Sum(item => item.Count),
                actorId,
                "ArticleIds=" + string.Join(',', ids)),
            started,
            cancellationToken);
    }

    /// <summary>
    /// Prints the card number of a customer as a label without price (feature 015, US6; FR-047, FR-048). The same printer checks, job,
    /// idempotency by <paramref name="jobId"/> and outcome as <see cref="PrintAsync"/>. The caller has checked that the customer is active.
    /// The job holds the card EAN and the <c>CustomerId</c>, never a name.
    /// </summary>
    public async Task<IResult> PrintCardLabelAsync(
        Guid jobId,
        Guid printerId,
        Guid customerId,
        string cardEan,
        int count,
        string actorId,
        CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        if (await PrinterRefusalAsync(jobId, printerId, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var snapshot = new List<LabelSnapshotItem> { new(null, cardEan, null, count, customerId) };
        return await PrintPreparedAsync(
            new PreparedPrint(
                jobId,
                printerId,
                CardHash(customerId, count),
                snapshot,
                1,
                count,
                actorId,
                "CustomerId=" + customerId.ToString("D")),
            started,
            cancellationToken);
    }

    /// <summary>The printer checks (research R7): <c>printerNotFound</c>, <c>notLabelPrinter</c>, <c>printerUnavailable</c>; <c>null</c> when the printer can take a job.</summary>
    private async Task<IResult?> PrinterRefusalAsync(Guid jobId, Guid printerId, CancellationToken cancellationToken)
    {
        var printer = await db.Printers.AsNoTracking()
            .Where(p => p.Id == printerId)
            .Select(p => new { p.Model, HasCertificate = p.CertificateDer != null })
            .FirstOrDefaultAsync(cancellationToken);
        if (printer is null)
        {
            return Refused(jobId, StatusCodes.Status404NotFound, "printerNotFound", null);
        }

        if (PrinterModels.TypeOf(printer.Model) != PrinterType.Label)
        {
            return Refused(jobId, StatusCodes.Status409Conflict, "notLabelPrinter", null);
        }

        var reportedState = await db.PrinterStates.AsNoTracking()
            .Where(state => state.PrinterId == printerId)
            .Select(state => new { state.Status, state.ReportedAt })
            .FirstOrDefaultAsync(cancellationToken);
        var reported = reportedState?.ReportedAt is null ? null : reportedState.Status;
        var connected = printer.HasCertificate && await presence.IsConnectedAsync(printerId, cancellationToken);
        var effective = PrinterStatus.Effective(printer.HasCertificate, connected, reported);
        if (!PrinterStatus.IsAvailable(effective))
        {
            return Refused(jobId, StatusCodes.Status409Conflict, "printerUnavailable", null, PrinterResponseValues.StatusName(effective));
        }

        return null;
    }

    /// <summary>
    /// Stores the job (or finds the one with the same <c>jobId</c>), rings the printer and waits for the outcome. A reused <c>jobId</c> with
    /// other content or another printer is refused (<c>jobIdReused</c>).
    /// </summary>
    private async Task<IResult> PrintPreparedAsync(PreparedPrint print, long started, CancellationToken cancellationToken)
    {
        var existing = await Existing(print.JobId, cancellationToken);
        if (existing is null)
        {
            var now = time.GetUtcNow();

            // Operational data only: rows older than 24 h are removed before each insert (no background job).
            await db.LabelPrintJobs.Where(job => job.CreatedAt < now - Retention).ExecuteDeleteAsync(cancellationToken);

            db.LabelPrintJobs.Add(new LabelPrintJob
            {
                Id = print.JobId,
                PrinterId = print.PrinterId,
                CreatedAt = now,
                ActorId = print.ActorId,
                Items = JsonSerializer.Serialize(print.Snapshot, SnapshotJson),
                ItemsHash = print.Hash,
                ArticleCount = print.ArticleCount,
                LabelCount = print.LabelCount,
                Status = LabelPrintStatus.Pending,
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException)
            {
                // A parallel request with the same jobId inserted first: wait on that job instead.
                db.ChangeTracker.Clear();
                existing = await Existing(print.JobId, cancellationToken);
                if (existing is null)
                {
                    throw;
                }
            }

            if (existing is null)
            {
                await RingAsync(print.PrinterId, print.JobId, cancellationToken);
            }
        }

        if (existing is not null && (!existing.ItemsHash.AsSpan().SequenceEqual(print.Hash) || existing.PrinterId != print.PrinterId))
        {
            return Refused(print.JobId, StatusCodes.Status409Conflict, "jobIdReused", null);
        }

        var (outcome, reason) = await AwaitOutcomeAsync(print.JobId, cancellationToken);
        var result = new LabelPrintResult(outcome, reason, print.ArticleCount, print.LabelCount);
        _logger.LogInformation(
            "LabelPrint {JobId} PrinterId={PrinterId} {Outcome} {Reason} {ArticleCount} {LabelCount} {DurationMs} {Subject} UserOid={UserOid}",
            print.JobId,
            print.PrinterId,
            outcome,
            reason ?? "-",
            print.ArticleCount,
            print.LabelCount,
            (long)time.GetElapsedTime(started).TotalMilliseconds,
            print.Subject,
            print.ActorId);
        return Results.Ok(result);
    }

    /// <summary>The canonical hash of a request: <c>articleId:count</c> per item, in order (detects a reused <c>jobId</c> with other items).</summary>
    public static byte[] Hash(IReadOnlyList<LabelPrintItem> items) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';', items.Select(item => $"{item.ArticleId:D}:{item.Count}"))));

    /// <summary>The canonical hash of a card print: the customer and the count (never equal to an article hash, which starts with a GUID).</summary>
    public static byte[] CardHash(Guid customerId, int count) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"customer:{customerId:D}:{count}"));

    private Task<LabelPrintJob?> Existing(Guid jobId, CancellationToken cancellationToken) =>
        db.LabelPrintJobs.AsNoTracking().Where(job => job.Id == jobId).FirstOrDefaultAsync(cancellationToken);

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
            await db.LabelPrintJobs
                .Where(job => job.Id == jobId && job.Status == LabelPrintStatus.Pending)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(job => job.Status, LabelPrintStatus.Failed)
                        .SetProperty(job => job.Reason, "printerOffline")
                        .SetProperty(job => job.CompletedAt, time.GetUtcNow()),
                    cancellationToken);
        }
    }

    private async Task<(string Outcome, string? Reason)> AwaitOutcomeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        while (true)
        {
            var row = await db.LabelPrintJobs.AsNoTracking()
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
                    var expired = await db.LabelPrintJobs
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

    private IResult Refused(Guid jobId, int status, string code, Guid? articleId, string? printerStatus = null)
    {
        _logger.LogInformation("LabelPrintRefused {JobId} {Code}", jobId, code);
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        if (articleId is { } id)
        {
            extensions["articleId"] = id;
        }

        if (printerStatus is not null)
        {
            extensions["printerStatus"] = printerStatus;
        }

        return Results.Problem(statusCode: status, extensions: extensions);
    }

    // ------------------------------------------------------------------ connector

    /// <summary>
    /// <c>Pending → Fetched</c>: the job document (gzip), or <c>null</c> (410) when this fetch did not win the transition: already
    /// fetched, expired, completed, purged, unknown, or a job of another printer than <paramref name="printerId"/> (not revealed).
    /// </summary>
    public async Task<byte[]?> FetchAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var notBefore = now - _options.FetchTimeout;
        var won = await db.LabelPrintJobs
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

        var items = await db.LabelPrintJobs.AsNoTracking().Where(job => job.Id == jobId).Select(job => job.Items).FirstAsync(cancellationToken);
        var snapshot = JsonSerializer.Deserialize<List<LabelSnapshotItem>>(items, SnapshotJson) ?? [];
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
            recorded = await db.LabelPrintJobs
                .Where(job => job.Id == jobId && job.PrinterId == printerId && job.Status == LabelPrintStatus.Fetched)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(job => job.Status, LabelPrintStatus.Sent)
                        .SetProperty(job => job.CompletedAt, now),
                    cancellationToken) == 1;
        }
        else
        {
            recorded = await db.LabelPrintJobs
                .Where(job => job.Id == jobId && job.PrinterId == printerId && job.Status == LabelPrintStatus.Fetched)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(job => job.Status, LabelPrintStatus.Failed)
                        .SetProperty(job => job.Reason, reason)
                        .SetProperty(job => job.CompletedAt, now),
                    cancellationToken) == 1
                || await db.LabelPrintJobs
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

public static class LabelPrintingServiceExtensions
{
    /// <summary>Registers the relay chosen by <see cref="LabelPrintingOptions.EffectiveRelay"/> and the print service.</summary>
    public static IServiceCollection AddLabelPrinting(this IServiceCollection services)
    {
        services.AddSingleton<ILabelRelay>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<LabelPrintingOptions>>().Value;
            return options.EffectiveRelay switch
            {
                LabelRelay.WebPubSub => new WebPubSubLabelRelay(options),
                LabelRelay.Test => new TestLabelRelay(provider.GetRequiredService<FakeLabelConnector>()),
                _ => new NoLabelRelay(),
            };
        });
        services.AddMemoryCache();
        services.AddSingleton<Kilian.Api.Printers.PrinterPresence>();
        services.AddScoped<LabelPrintService>();
        return services;
    }
}
