using Kilian.Api.Data;
using Kilian.Api.Pos;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>A change of the outage rows that the caller logs after its transaction committed (the log line must not announce an outage that was rolled back).</summary>
public sealed record OutageChange(Guid RegisterId, Guid OutageId, FiscalOutageKind Kind, bool Opened);

/// <summary>
/// Outages of a register (feature 012, T088, T090, T092; spec FR-017 to FR-020; research R6; data-model <c>FiscalOutages</c>). There is at most one open outage per register
/// (<c>RegisterFiscalStates.OpenOutageId</c>, backed by a filtered unique index). Every change runs inside a transaction that already holds the register's
/// <c>RegisterFiscalStates</c> lock, which is the lock order's guard for this table (<c>… → RegisterFiscalStates → … → FiscalOutages</c>, the outage row is the last one taken): two
/// results, a result and the 3 s mark, or a result and a recorder can therefore never open two outages, join a receipt twice or end one twice.
/// <list type="bullet">
/// <item><b>Open or join</b>: <see cref="OpenOrJoinAsync"/>. A receipt joins once (<c>FiscalReceipts.OutageId</c> is set by a conditional update, <c>AffectedCount</c> grows only when that update changed
/// a row). A device failure that is reported while an "unreachable" outage is open joins it and extends <c>Cause</c>; the kind of an open outage never changes.</item>
/// <item><b>End</b>: <see cref="EndAsync"/>, by the null receipt that was signed without the failure bit.</item>
/// <item><b>The 3 s mark</b>: <see cref="MarkReceiptAsync"/> is its own short transaction: one conditional update of <c>OutageReceiptAt</c> plus open or join.</item>
/// </list>
/// </summary>
public sealed class OutageService(KilianDbContext db, TimeProvider time, ILogger<OutageService> logger)
{
    /// <summary>The cloud cashbox answered, but the signature device failed (<c>ftState</c> has the bit <c>0x02</c>).</summary>
    public const string CauseScuFailed = "scuFailed";

    // ------------------------------------------------------------------ the 3 s mark

    /// <summary>
    /// The 3 s rule (research R6): marks a still pending receipt as outage receipt (<c>OutageReceiptAt</c>, one conditional update) and opens or joins the register's outage of kind
    /// <see cref="FiscalOutageKind.MiddlewareUnreachable"/>, in one short transaction under the <c>RegisterFiscalStates</c> lock. A result that is stored first wins (the receipt is no longer
    /// pending: <c>false</c>, no outage receipt); a mark that was set earlier stays and counts as outage receipt. Returns whether the receipt is an outage receipt now.
    /// </summary>
    public async Task<bool> MarkReceiptAsync(Guid transactionId, string? cause, CancellationToken cancellationToken)
    {
        var located = await db.FiscalReceipts.AsNoTracking().Where(f => f.TransactionId == transactionId)
            .Select(f => new { f.RegisterId, f.Status, f.OutageReceiptAt }).FirstOrDefaultAsync(cancellationToken);
        if (located is null || located.Status != FiscalReceiptStatus.Pending)
        {
            return false;
        }

        OutageChange? change = null;
        var marked = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            change = null;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: RegisterFiscalStates first, the outage row last. The result takes the same lock, so exactly one of mark and result comes first.
            var state = await db.LockAsync<RegisterFiscalState>(located.RegisterId, cancellationToken);
            var now = time.GetUtcNow();
            var changed = await db.FiscalReceipts
                .Where(f => f.TransactionId == transactionId && f.Status == FiscalReceiptStatus.Pending && f.OutageReceiptAt == null)
                .ExecuteUpdateAsync(f => f.SetProperty(x => x.OutageReceiptAt, (DateTimeOffset?)now), cancellationToken);
            if (changed == 0)
            {
                await transaction.CommitAsync(cancellationToken);
                return await db.FiscalReceipts.AsNoTracking()
                    .AnyAsync(f => f.TransactionId == transactionId && f.Status == FiscalReceiptStatus.Pending && f.OutageReceiptAt != null, cancellationToken);
            }

            if (state is not null)
            {
                var info = await db.RegisterTransactions.AsNoTracking().Where(t => t.Id == transactionId)
                    .Select(t => new { t.RecordedAt, t.Kind }).SingleAsync(cancellationToken);
                change = await OpenOrJoinAsync(
                    state,
                    transactionId,
                    FiscalOutageKind.MiddlewareUnreachable,
                    cause,
                    counts: info.Kind != TransactionKind.Null,
                    info.RecordedAt,
                    cancellationToken);
            }
            else
            {
                logger.LogError("FiscalStateMissing {RegisterId}", located.RegisterId);
            }

            await transaction.CommitAsync(cancellationToken);
            return true;
        });

        Log(change);
        return marked;
    }

    // ------------------------------------------------------------------ open, join, end (inside the caller's transaction, under the RegisterFiscalStates lock)

    /// <summary>
    /// Opens the register's outage or joins the open one with <paramref name="transactionId"/>. Call inside a transaction that holds the <c>RegisterFiscalStates</c> lock of
    /// <paramref name="state"/> (tracked). <paramref name="counts"/> says whether the receipt adds to <c>AffectedCount</c> (null receipts do not). Returns the change when an outage was
    /// opened, <c>null</c> otherwise.
    /// </summary>
    internal async Task<OutageChange?> OpenOrJoinAsync(
        RegisterFiscalState state,
        Guid transactionId,
        FiscalOutageKind kind,
        string? cause,
        bool counts,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var registerId = state.RegisterId;
        Guid? outageId = null;
        if (state.OpenOutageId is { } open)
        {
            var stillOpen = await db.FiscalOutages.AsNoTracking().AnyAsync(o => o.Id == open && o.EndedAt == null, cancellationToken);
            if (stillOpen)
            {
                outageId = open;
            }
            else
            {
                // The pointer never outlives an outage (EndAsync clears it); repair it rather than fail a signing.
                logger.LogError("FiscalOutagePointerStale {RegisterId} {OutageId}", registerId, open);
                state.OpenOutageId = null;
            }
        }

        if (outageId is { } joined)
        {
            var joinedNow = await db.FiscalReceipts.Where(f => f.TransactionId == transactionId && f.OutageId == null)
                .ExecuteUpdateAsync(f => f.SetProperty(x => x.OutageId, (Guid?)joined), cancellationToken);
            var increment = joinedNow == 1 && counts ? 1 : 0;
            var existing = await db.FiscalOutages.AsNoTracking().Where(o => o.Id == joined).Select(o => o.Cause).SingleAsync(cancellationToken);
            var merged = MergeCause(existing, cause);
            await db.FiscalOutages.Where(o => o.Id == joined)
                .ExecuteUpdateAsync(o => o.SetProperty(x => x.AffectedCount, x => x.AffectedCount + increment).SetProperty(x => x.Cause, merged), cancellationToken);
            return null;
        }

        var outage = new FiscalOutage
        {
            RegisterId = registerId,
            Kind = kind,
            StartedAt = startedAt,
            AffectedCount = 0,
            Cause = MergeCause(null, cause),
        };
        db.FiscalOutages.Add(outage);
        state.OpenOutageId = outage.Id;
        await db.SaveChangesAsync(cancellationToken);
        await db.FiscalReceipts.Where(f => f.TransactionId == transactionId && f.OutageId == null)
            .ExecuteUpdateAsync(f => f.SetProperty(x => x.OutageId, (Guid?)outage.Id), cancellationToken);
        if (counts)
        {
            await db.FiscalOutages.Where(o => o.Id == outage.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.AffectedCount, 1), cancellationToken);
        }

        return new OutageChange(registerId, outage.Id, kind, Opened: true);
    }

    /// <summary>
    /// Ends the register's open outage by the null receipt <paramref name="endedByTransactionId"/> (<c>EndedAt</c>, <c>EndedByTransactionId</c>, the state's pointer cleared). One conditional
    /// update (<c>WHERE EndedAt IS NULL</c>), so a repeat ends nothing. Call under the <c>RegisterFiscalStates</c> lock; <paramref name="state"/> is tracked.
    /// </summary>
    internal async Task<OutageChange?> EndAsync(RegisterFiscalState state, Guid outageId, Guid endedByTransactionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var kind = await db.FiscalOutages.AsNoTracking().Where(o => o.Id == outageId).Select(o => o.Kind).SingleAsync(cancellationToken);
        var ended = await db.FiscalOutages.Where(o => o.Id == outageId && o.EndedAt == null)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.EndedAt, (DateTimeOffset?)now).SetProperty(x => x.EndedByTransactionId, (Guid?)endedByTransactionId), cancellationToken);
        if (state.OpenOutageId == outageId)
        {
            state.OpenOutageId = null;
        }

        return ended == 1 ? new OutageChange(state.RegisterId, outageId, kind, Opened: false) : null;
    }

    // ------------------------------------------------------------------ reporting (T092)

    /// <summary>
    /// The stamp "Ausfall an FinanzOnline gemeldet": one conditional update (<c>WHERE ReportedAt IS NULL</c>), so the first stamp stays. <c>null</c> for an outage that is not the register's,
    /// <c>true</c> when this call stamped it, <c>false</c> when it was stamped before.
    /// </summary>
    public async Task<bool?> ReportAsync(Guid registerId, Guid outageId, Guid actorId, string actorName, CancellationToken cancellationToken)
    {
        if (!await db.FiscalOutages.AsNoTracking().AnyAsync(o => o.Id == outageId && o.RegisterId == registerId, cancellationToken))
        {
            return null;
        }

        var now = time.GetUtcNow();
        return await db.FiscalOutages.Where(o => o.Id == outageId && o.RegisterId == registerId && o.ReportedAt == null)
            .ExecuteUpdateAsync(
                o => o.SetProperty(x => x.ReportedAt, (DateTimeOffset?)now).SetProperty(x => x.ReportedById, (Guid?)actorId).SetProperty(x => x.ReportedByName, actorName),
                cancellationToken) == 1;
    }

    // ------------------------------------------------------------------ logs and causes

    /// <summary>Logs the changes after the transaction committed. The templates are the ones the alert of <c>infra/modules/alerts.bicep</c> (T023) reads.</summary>
    internal void Log(OutageChange? change)
    {
        if (change is null)
        {
            return;
        }

        if (change.Opened)
        {
            logger.LogWarning("FiscalOutage opened {RegisterId} {OutageId} {Kind}", change.RegisterId, change.OutageId, RegisterFiscalSummary.OutageKindName(change.Kind));
        }
        else
        {
            logger.LogInformation("FiscalOutage ended {RegisterId} {OutageId}", change.RegisterId, change.OutageId);
        }
    }

    /// <summary>Adds <paramref name="added"/> to the comma separated cause codes unless it is there, cut to the column length.</summary>
    internal static string? MergeCause(string? existing, string? added)
    {
        if (string.IsNullOrWhiteSpace(added))
        {
            return existing;
        }

        var code = added.Trim();
        var codes = (existing ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!codes.Contains(code, StringComparer.Ordinal))
        {
            codes.Add(code);
        }

        var text = string.Join(',', codes);
        return text.Length > FiscalOutage.CauseMaxLength ? text[..FiscalOutage.CauseMaxLength] : text;
    }
}
