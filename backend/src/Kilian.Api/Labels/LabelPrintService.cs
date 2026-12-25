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
/// One entry of the snapshot stored in <see cref="PrintJob.Items"/>: what is printed, whatever happens to the article later (FR-010).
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
    PrintJobService jobs,
    TimeProvider time,
    ILoggerFactory loggers)
{
    internal static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    private readonly ILogger _logger = loggers.CreateLogger("Kilian.Api.Labels");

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
        if (await jobs.CheckPrinterAsync(request.PrinterId, PrinterType.Label, cancellationToken) is { } refusal)
        {
            return Refused(request.JobId, refusal.StatusCode, refusal.Code, null, refusal.PrinterStatus);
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
        if (await jobs.CheckPrinterAsync(printerId, PrinterType.Label, cancellationToken) is { } refusal)
        {
            return Refused(jobId, refusal.StatusCode, refusal.Code, null, refusal.PrinterStatus);
        }

        var snapshot = new List<LabelSnapshotItem> { new(null, cardEan, null, count, customerId) };
        return await PrintPreparedAsync(
            new PreparedPrint(jobId, printerId, CardHash(customerId, count), snapshot, 1, count, actorId, "CustomerId=" + customerId.ToString("D")),
            started,
            cancellationToken);
    }

    /// <summary>
    /// Stores the job (or finds the one with the same <c>jobId</c>), rings the printer and waits for the outcome. A reused <c>jobId</c> with
    /// other content or another printer is refused (<c>jobIdReused</c>).
    /// </summary>
    private async Task<IResult> PrintPreparedAsync(PreparedPrint print, long started, CancellationToken cancellationToken)
    {
        var existing = await jobs.ExistingAsync(print.JobId, cancellationToken);
        if (existing is null)
        {
            var inserted = await jobs.StoreAsync(
                new PrintJob
                {
                    Id = print.JobId,
                    PrinterId = print.PrinterId,
                    ActorId = print.ActorId,
                    Items = JsonSerializer.Serialize(print.Snapshot, SnapshotJson),
                    ItemsHash = print.Hash,
                    ArticleCount = print.ArticleCount,
                    LabelCount = print.LabelCount,
                },
                cancellationToken);
            existing = inserted ? null : await jobs.ExistingAsync(print.JobId, cancellationToken);
        }

        if (existing is not null && (existing.Kind != PrintJobKind.Labels || !existing.ItemsHash.AsSpan().SequenceEqual(print.Hash) || existing.PrinterId != print.PrinterId))
        {
            return Refused(print.JobId, StatusCodes.Status409Conflict, "jobIdReused", null);
        }

        var (outcome, reason) = await jobs.AwaitOutcomeAsync(print.JobId, cancellationToken);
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

    /// <summary>The job document of a job of <paramref name="printerId"/> (see <see cref="PrintJobService.FetchAsync"/>).</summary>
    public Task<byte[]?> FetchAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken) =>
        jobs.FetchAsync(printerId, jobId, cancellationToken);

    /// <summary>Records the connector's result (see <see cref="PrintJobService.ReportAsync"/>).</summary>
    public Task<bool> ReportAsync(Guid printerId, Guid jobId, bool sent, string? reason, CancellationToken cancellationToken) =>
        jobs.ReportAsync(printerId, jobId, sent, reason, cancellationToken);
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
        services.AddScoped<PrintJobService>();
        services.AddScoped<LabelPrintService>();
        return services;
    }
}
