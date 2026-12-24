using System.Diagnostics;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Kilian.Api.Pos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Receipts;

/// <summary>
/// Prints the receipt of a recorded transaction (feature 012, T059; research R5, R6, R23). Every state change of a <c>ReceiptPrints</c> row is one conditional update
/// (<c>WHERE Outcome = @from</c>), so two hosts and a retry never print a row twice. Nothing here runs inside a database transaction (010 R15): the wait for the
/// signature, the rendering and the print job are plain reads and conditional updates.
/// <para>
/// The automatic print (<see cref="RunAutomaticAsync"/>) takes a row that <see cref="ClaimAsync"/> moved from <c>Queued</c> to <c>Pending</c>. It waits at most
/// <see cref="ReceiptAutoPrintOptions.SignatureWait"/> for the receipt to leave <c>Pending</c>, renders it from stored data and sends it as a <c>Receipt</c> job to the
/// register's receipt printer. A receipt that is still unsigned after the wait is an outage receipt: <see cref="OutageService.MarkReceiptAsync"/> marks it (<c>OutageReceiptAt</c>, one conditional update, the outage
/// opened or joined in the same short transaction) and it is printed as the customer's original and a "Zweitschrift", two pages of one job and two <c>ReceiptPrints</c> rows
/// (<see cref="PrintOutagePairAsync"/>). The signature follows late (<see cref="FiscalRequestService"/>).
/// </para>
/// </summary>
public sealed class ReceiptPrintService(
    KilianDbContext db,
    PrintJobService jobs,
    OutageService outages,
    Fiscal.FiscalSigningHealth health,
    IOptions<Fiscal.FiscalCloudOptions> cloud,
    ShopClock clock,
    TimeProvider time,
    IOptions<ReceiptAutoPrintOptions> options,
    ILogger<ReceiptPrintService> logger)
{
    private static readonly TimeSpan SignaturePoll = TimeSpan.FromMilliseconds(100);
    private const string SystemActor = "system";

    // ------------------------------------------------------------------ queue

    /// <summary><c>Queued → Pending</c>: <c>true</c> when this call won the row (the first host to claim it prints it).</summary>
    public async Task<bool> ClaimAsync(Guid printId, CancellationToken cancellationToken) =>
        await db.ReceiptPrints.Where(p => p.Id == printId && p.Outcome == ReceiptPrintOutcome.Queued)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.Outcome, ReceiptPrintOutcome.Pending), cancellationToken) == 1;

    /// <summary>
    /// <c>Queued → Failed</c> with the reason <c>expired</c> for a row that has waited longer than <see cref="ReceiptAutoPrintOptions.Expiry"/>, so no stale receipt comes
    /// out after a restart. <c>true</c> when this call changed the row.
    /// </summary>
    public async Task<bool> ExpireAsync(Guid printId, CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow() - options.Value.Expiry;
        var expired = await db.ReceiptPrints.Where(p => p.Id == printId && p.Outcome == ReceiptPrintOutcome.Queued && p.RequestedAt < cutoff)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.Outcome, ReceiptPrintOutcome.Failed).SetProperty(x => x.Reason, "expired"), cancellationToken);
        if (expired == 1)
        {
            logger.LogWarning("ReceiptPrint {PrintId} {Outcome} {Reason}", printId, "failed", "expired");
        }

        return expired == 1;
    }

    /// <summary>The ids of the rows still queued, oldest first (the recovery poll; one indexed query).</summary>
    public async Task<List<Guid>> QueuedAsync(int limit, CancellationToken cancellationToken) =>
        await db.ReceiptPrints.AsNoTracking().Where(p => p.Outcome == ReceiptPrintOutcome.Queued)
            .OrderBy(p => p.RequestedAt).Select(p => p.Id).Take(limit).ToListAsync(cancellationToken);

    // ------------------------------------------------------------------ signature

    /// <summary>
    /// Waits until the transaction's fiscal receipt has left <c>Pending</c>, at most <see cref="ReceiptAutoPrintOptions.SignatureWait"/> counted from
    /// <paramref name="recordedAt"/> (polling every 100 ms), and returns its status; <c>null</c> when the transaction has no fiscal receipt (nothing will ever sign it).
    /// The limit is measured on both the host clock and a stopwatch, whichever is further on, so a stopped test clock cannot make the wait endless.
    /// </summary>
    public async Task<FiscalReceiptStatus?> WaitForSignatureAsync(Guid transactionId, DateTimeOffset recordedAt, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var wait = options.Value.SignatureWait;
        while (true)
        {
            var status = await db.FiscalReceipts.AsNoTracking().Where(f => f.TransactionId == transactionId)
                .Select(f => (FiscalReceiptStatus?)f.Status).FirstOrDefaultAsync(cancellationToken);
            if (status is not FiscalReceiptStatus.Pending)
            {
                return status;
            }

            var waited = TimeSpan.FromTicks(Math.Max((time.GetUtcNow() - recordedAt).Ticks, Stopwatch.GetElapsedTime(started).Ticks));
            if (waited >= wait)
            {
                return FiscalReceiptStatus.Pending;
            }

            await Task.Delay(SignaturePoll, cancellationToken);
        }
    }

    // ------------------------------------------------------------------ automatic print

    /// <summary>Prints a claimed automatic row (outcome <c>Pending</c>) and records the outcome. Never throws for a failed print; the row ends <c>Sent</c>, <c>Failed</c> or <c>Unknown</c>.</summary>
    public async Task RunAutomaticAsync(Guid printId, CancellationToken cancellationToken)
    {
        var print = await db.ReceiptPrints.AsNoTracking().FirstOrDefaultAsync(p => p.Id == printId, cancellationToken);
        if (print is null)
        {
            return;
        }

        var transaction = await db.RegisterTransactions.AsNoTracking().Where(t => t.Id == print.TransactionId)
            .Select(t => new { t.Id, t.RecordedAt }).FirstAsync(cancellationToken);
        var status = await WaitForSignatureAsync(transaction.Id, transaction.RecordedAt, cancellationToken);
        var outage = false;
        if (status == FiscalReceiptStatus.Pending)
        {
            // The outage branch (T090): one conditional update marks the receipt and opens or joins the outage in one short transaction; a signature that came in meanwhile wins.
            outage = await outages.MarkReceiptAsync(transaction.Id, await CauseAsync(cancellationToken), cancellationToken);
        }

        if (outage)
        {
            await PrintOutagePairAsync(print, SystemActor, cancellationToken);
            return;
        }

        var (outcome, reason, jobId, _) = await PrintAsync(print.Id, print.TransactionId, print.PrinterId, ReceiptPrintVariant.Original, ReceiptCopyKind.None, false, SystemActor, cancellationToken);
        await FinishAsync(print.Id, outcome, reason, jobId, ReceiptPrintVariant.Original, cancellationToken);
    }

    /// <summary>The cause code of an outage that the 3 s rule detects: signing is not set up, the credentials were rejected, the last call got no answer, or the cloud simply did not answer in time.</summary>
    private Task<string> CauseAsync(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        return Task.FromResult(health.Cause(cloud.Value.IsConfigured));
    }

    // ------------------------------------------------------------------ "Beleg drucken"

    /// <summary>The wait for a print that another request of the same <c>printId</c> is still running (the answer to a repeat), at most this long.</summary>
    private static readonly TimeSpan RepeatWait = TimeSpan.FromSeconds(25);

    /// <summary>What <see cref="PrintOnRequestAsync"/> found: a refusal code (<c>noReceiptPrinter</c>, <c>idConflict</c>) or the state of the print; both <c>null</c> for an unknown transaction.</summary>
    public sealed record RequestedPrint(string? RefusalCode, ReceiptPrintStateResponse? State);

    /// <summary>
    /// "Beleg drucken" (spec FR-023, FR-027; research R6, R25): prints the receipt of a transaction of <paramref name="registerId"/> on the register's receipt printer and waits for the outcome.
    /// Idempotent by <paramref name="printId"/>: a repeat answers the stored print (and waits for it when the first request still runs). It prints the original when no original is known to have
    /// succeeded or to have an unknown outcome, a copy otherwise. An original of a receipt that is still unsigned after 3 s is marked as outage receipt and printed together with its Zweitschrift.
    /// A printer that is not ready (011 FR-020a) fails the print with <c>printerUnavailable</c> and its status without storing a job. Nothing here runs inside a database transaction.
    /// </summary>
    public async Task<RequestedPrint> PrintOnRequestAsync(Guid registerId, Guid transactionId, Guid printId, Auth.CurrentUser actor, CancellationToken cancellationToken)
    {
        var exists = await db.RegisterTransactions.AsNoTracking().AnyAsync(t => t.Id == transactionId && t.RegisterId == registerId, cancellationToken)
            && await db.FiscalReceipts.AsNoTracking().AnyAsync(f => f.TransactionId == transactionId, cancellationToken);
        if (!exists)
        {
            return new RequestedPrint(null, null);
        }

        if (await db.ReceiptPrints.AsNoTracking().FirstOrDefaultAsync(p => p.Id == printId, cancellationToken) is { } stored)
        {
            return stored.TransactionId == transactionId ? await AnswerStoredAsync(stored, null, cancellationToken) : new RequestedPrint(Pos.PosRefusal.IdConflict, null);
        }

        var printerId = await db.Registers.AsNoTracking().Where(r => r.Id == registerId).Select(r => r.ReceiptPrinterId).FirstAsync(cancellationToken);
        var printerName = printerId is { } chosen
            ? await db.Printers.AsNoTracking().Where(p => p.Id == chosen).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken)
            : null;
        if (printerId is not { } receiptPrinterId || printerName is null)
        {
            return new RequestedPrint(Pos.PosRefusal.NoReceiptPrinter, null);
        }

        var check = await jobs.CheckPrinterAsync(receiptPrinterId, Printers.PrinterType.Receipt, cancellationToken);
        if (check is { Code: not "printerUnavailable" })
        {
            return new RequestedPrint(Pos.PosRefusal.NoReceiptPrinter, null);
        }

        var prior = await db.ReceiptPrints.AsNoTracking().Where(p => p.TransactionId == transactionId).ToListAsync(cancellationToken);
        var hasOriginal = prior.Any(p => ReceiptPrintSummary.IsOriginal(p.Variant) && p.Outcome is ReceiptPrintOutcome.Sent or ReceiptPrintOutcome.Unknown);

        // An original of an unsigned receipt waits for the signature like the automatic print does; a printer that is not ready issues nothing, so nothing is marked then.
        var outage = false;
        if (!hasOriginal && check is null)
        {
            outage = await MarkOutageIfUnsignedAsync(transactionId, cancellationToken);
        }

        var variant = hasOriginal ? ReceiptPrintVariant.Copy : outage ? ReceiptPrintVariant.OutageOriginal : ReceiptPrintVariant.Original;
        var row = new ReceiptPrint
        {
            Id = printId,
            TransactionId = transactionId,
            Variant = variant,
            PrinterId = receiptPrinterId,
            PrinterName = printerName.Length > ReceiptPrint.PrinterNameMaxLength ? printerName[..ReceiptPrint.PrinterNameMaxLength] : printerName,
            Automatic = false,
            RequestedAt = time.GetUtcNow(),
            RequestedById = Guid.TryParse(actor.Id, out var actorGuid) ? actorGuid : Guid.Empty,
            RequestedByName = actor.DisplayName,
            Outcome = check is null ? ReceiptPrintOutcome.Pending : ReceiptPrintOutcome.Failed,
            Reason = check is null ? null : "printerUnavailable",
        };
        db.ReceiptPrints.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // The same printId was stored by a parallel request: answer that one.
            db.ChangeTracker.Clear();
            if (await db.ReceiptPrints.AsNoTracking().FirstOrDefaultAsync(p => p.Id == printId, cancellationToken) is { } raced && raced.TransactionId == transactionId)
            {
                return await AnswerStoredAsync(raced, null, cancellationToken);
            }

            throw;
        }

        db.ChangeTracker.Clear();
        if (check is not null)
        {
            logger.LogInformation("ReceiptPrint {PrintId} {Outcome} {Reason} {Recorded}", printId, "failed", "printerUnavailable", true);
            return await AnswerStoredAsync(row, check.PrinterStatus, cancellationToken);
        }

        string? printerStatus;
        if (outage)
        {
            printerStatus = (await PrintOutagePairAsync(row, actor.Id, cancellationToken)).PrinterStatus;
        }
        else
        {
            var copy = variant == ReceiptPrintVariant.Copy ? ReceiptCopyKind.Copy : ReceiptCopyKind.None;
            var (outcome, reason, jobId, status) = await PrintAsync(printId, transactionId, receiptPrinterId, variant, copy, false, actor.Id, cancellationToken);
            await FinishAsync(printId, outcome, reason, jobId, variant, cancellationToken);
            printerStatus = status;
        }

        return await AnswerStoredAsync(await db.ReceiptPrints.AsNoTracking().FirstAsync(p => p.Id == printId, cancellationToken), printerStatus, cancellationToken);
    }

    /// <summary>
    /// Waits at most 3 s for the signature of a receipt that is printed as an original now; when it is still unsigned, marks it as outage receipt (one conditional update: a signature that
    /// came in meanwhile wins) and says so. A receipt marked earlier (an automatic print that never reached the printer) is still an outage receipt while unsigned.
    /// </summary>
    private async Task<bool> MarkOutageIfUnsignedAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        if (await WaitForSignatureAsync(transactionId, time.GetUtcNow(), cancellationToken) != FiscalReceiptStatus.Pending)
        {
            return false;
        }

        return await outages.MarkReceiptAsync(transactionId, await CauseAsync(cancellationToken), cancellationToken);
    }

    /// <summary>The state of a stored print; a print that is still <c>Pending</c> (another request runs it) is waited for, at most <see cref="RepeatWait"/>.</summary>
    private async Task<RequestedPrint> AnswerStoredAsync(ReceiptPrint print, string? printerStatus, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (print.Outcome == ReceiptPrintOutcome.Pending && Stopwatch.GetElapsedTime(started) < RepeatWait)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            print = await db.ReceiptPrints.AsNoTracking().FirstAsync(p => p.Id == print.Id, cancellationToken);
        }

        return new RequestedPrint(null, await ReceiptPrintStateResponse.LoadAsync(db, print, printerStatus, cancellationToken));
    }

    /// <summary>
    /// Prints an outage receipt (spec FR-017, research R6): the customer's <c>OutageOriginal</c> and the <c>OutageDuplicate</c> ("Zweitschrift") as the two pages of one job. The original's row
    /// (<paramref name="original"/>, <c>Pending</c>) and the Zweitschrift's row, which is inserted here and is requested by whoever requested the original (the system for an automatic print, a
    /// person for "Beleg drucken"), share the job and its outcome. A printer that is not ready fails both rows with <c>printerUnavailable</c>.
    /// </summary>
    private async Task<PrintResult> PrintOutagePairAsync(ReceiptPrint original, string actorId, CancellationToken cancellationToken)
    {
        var duplicate = new ReceiptPrint
        {
            Id = Guid.CreateVersion7(),
            TransactionId = original.TransactionId,
            Variant = ReceiptPrintVariant.OutageDuplicate,
            PrinterId = original.PrinterId,
            PrinterName = original.PrinterName,
            Automatic = original.Automatic,
            RequestedAt = time.GetUtcNow(),
            RequestedById = original.RequestedById,
            RequestedByName = original.RequestedByName,
            Outcome = ReceiptPrintOutcome.Pending,
        };
        db.ReceiptPrints.Add(duplicate);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        var first = await ReceiptModelLoader.LoadAsync(db, clock, original.TransactionId, ReceiptCopyKind.None, outage: true, cancellationToken);
        var second = await ReceiptModelLoader.LoadAsync(db, clock, original.TransactionId, ReceiptCopyKind.Zweitschrift, outage: true, cancellationToken);
        PrintResult result;
        Guid? storedJobId = null;
        if (first is null || second is null)
        {
            result = new PrintResult(ReceiptPrintOutcome.Failed, "notReached", null, null);
        }
        else
        {
            var pages = new[] { ReceiptRenderer.Render(first).ToPbm(), ReceiptRenderer.Render(second).ToPbm() };
            var jobId = Guid.CreateVersion7();
            await db.ReceiptPrints.Where(p => (p.Id == original.Id || p.Id == duplicate.Id) && p.Outcome == ReceiptPrintOutcome.Pending)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.JobId, (Guid?)jobId), cancellationToken);
            var sent = await jobs.PrintReceiptAsync(jobId, original.PrinterId, pages, DocumentName(jobId, first), actorId, cancellationToken);
            if (sent.Refusal is not null)
            {
                await db.ReceiptPrints.Where(p => p.Id == original.Id || p.Id == duplicate.Id).ExecuteUpdateAsync(p => p.SetProperty(x => x.JobId, (Guid?)null), cancellationToken);
                result = new PrintResult(ReceiptPrintOutcome.Failed, "printerUnavailable", null, sent.Refusal.PrinterStatus);
            }
            else
            {
                storedJobId = jobId;
                result = sent.Outcome switch
                {
                    "sent" => new PrintResult(ReceiptPrintOutcome.Sent, null, jobId, null),
                    "unknown" => new PrintResult(ReceiptPrintOutcome.Unknown, null, jobId, null),
                    _ => new PrintResult(ReceiptPrintOutcome.Failed, Reason(sent.Reason), jobId, null),
                };
            }
        }

        await FinishAsync(original.Id, result.Outcome, result.Reason, storedJobId, ReceiptPrintVariant.OutageOriginal, cancellationToken);
        await FinishAsync(duplicate.Id, result.Outcome, result.Reason, storedJobId, ReceiptPrintVariant.OutageDuplicate, cancellationToken);
        return result;
    }

    /// <summary>The result of rendering and sending one print: the stored outcome and, for <c>printerUnavailable</c>, the printer's effective status.</summary>
    private sealed record PrintResult(ReceiptPrintOutcome Outcome, string? Reason, Guid? JobId, string? PrinterStatus)
    {
        public void Deconstruct(out ReceiptPrintOutcome outcome, out string? reason, out Guid? jobId, out string? printerStatus) =>
            (outcome, reason, jobId, printerStatus) = (Outcome, Reason, JobId, PrinterStatus);
    }

    /// <summary>Renders and sends one print; the job id is stored on the row before the wait, so the row names its job while it is still pending.</summary>
    private async Task<PrintResult> PrintAsync(
        Guid printId,
        Guid transactionId,
        Guid printerId,
        ReceiptPrintVariant variant,
        ReceiptCopyKind copy,
        bool outage,
        string actorId,
        CancellationToken cancellationToken)
    {
        var model = await ReceiptModelLoader.LoadAsync(db, clock, transactionId, copy, outage, cancellationToken);
        if (model is null)
        {
            return new PrintResult(ReceiptPrintOutcome.Failed, "notReached", null, null);
        }

        var pages = new[] { ReceiptRenderer.Render(model).ToPbm() };
        var jobId = Guid.CreateVersion7();
        var documentName = DocumentName(jobId, model);
        await db.ReceiptPrints.Where(p => p.Id == printId && p.Outcome == ReceiptPrintOutcome.Pending)
            .ExecuteUpdateAsync(p => p.SetProperty(x => x.JobId, (Guid?)jobId).SetProperty(x => x.Variant, variant), cancellationToken);

        var result = await jobs.PrintReceiptAsync(jobId, printerId, pages, documentName, actorId, cancellationToken);
        if (result.Refusal is not null)
        {
            // Nothing was stored: no job exists, so the row names none.
            await db.ReceiptPrints.Where(p => p.Id == printId).ExecuteUpdateAsync(p => p.SetProperty(x => x.JobId, (Guid?)null), cancellationToken);
            return new PrintResult(ReceiptPrintOutcome.Failed, "printerUnavailable", null, result.Refusal.PrinterStatus);
        }

        return result.Outcome switch
        {
            "sent" => new PrintResult(ReceiptPrintOutcome.Sent, null, jobId, null),
            "unknown" => new PrintResult(ReceiptPrintOutcome.Unknown, null, jobId, null),
            _ => new PrintResult(ReceiptPrintOutcome.Failed, Reason(result.Reason), jobId, null),
        };
    }

    private static string? Reason(string? reason) =>
        reason is null ? "printerError" : reason.Length > ReceiptPrint.ReasonMaxLength ? reason[..ReceiptPrint.ReasonMaxLength] : reason;

    /// <summary>The spooler document name of a receipt job (contracts/connector.md): <c>KILIAN &lt;jobId&gt; B &lt;Belegnummer&gt; &lt;Kassa&gt;</c>.</summary>
    internal static string DocumentName(Guid jobId, ReceiptModel model) =>
        $"KILIAN {jobId:D} B {(string.IsNullOrWhiteSpace(model.ReceiptNumber) ? "-" : model.ReceiptNumber.Replace(' ', '_'))} {model.RegisterName}";

    /// <summary><c>Pending → outcome</c>; the row keeps its job id. A row that was changed meanwhile (never expected) is left alone.</summary>
    private async Task FinishAsync(Guid printId, ReceiptPrintOutcome outcome, string? reason, Guid? jobId, ReceiptPrintVariant variant, CancellationToken cancellationToken)
    {
        var changed = await db.ReceiptPrints.Where(p => p.Id == printId && p.Outcome == ReceiptPrintOutcome.Pending)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.Outcome, outcome).SetProperty(x => x.Reason, reason).SetProperty(x => x.JobId, jobId).SetProperty(x => x.Variant, variant),
                cancellationToken);
        logger.LogInformation("ReceiptPrint {PrintId} {Outcome} {Reason} {Recorded}", printId, PrintOutcomeResponse.OutcomeName(outcome), reason ?? "-", changed == 1);
    }
}
