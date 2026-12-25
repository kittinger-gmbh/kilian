using Kilian.Api.Data;
using Kilian.Api.Pos;
using Kilian.Api.Receipts;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>
/// The fiscal state of a register on its tile and sales screen (contract <c>RegisterFiscalSummary</c>, feature 012 T079; spec FR-022a, FR-038, research R25): the status, whether the
/// start receipt was checked, the open outage, whether the receipt printer is ready and <see cref="ReceiptsNotPrinted"/>, the sales and cancellations of today without a printed original.
/// <see cref="OutageReportDue"/> (T092, the admin tile's "Meldung an FinanzOnline fällig") is <c>true</c> while an open outage must be reported (48 h rule) and <c>null</c> otherwise.
/// </summary>
public sealed record RegisterFiscalSummary(
    string Status,
    bool StartReceiptChecked,
    DateTimeOffset? OutageSince,
    string? OutageKind,
    bool PrinterReady,
    int ReceiptsNotPrinted,
    bool? OutageReportDue = null,
    bool? ConnectionWarning = null)
{
    /// <summary>The wire value of an outage kind.</summary>
    public static string OutageKindName(FiscalOutageKind kind) => kind == FiscalOutageKind.DeviceFailed ? "deviceFailed" : "middlewareUnreachable";

    /// <summary>
    /// The summaries of <paramref name="registers"/>, keyed by register id, in a fixed number of queries (the register list reads them for every tile). <paramref name="printerReady"/>
    /// says whether the register's receipt printer is ready (feature 011's effective status), <paramref name="today"/> is the shop's calendar date and <paramref name="expiry"/> how long a
    /// queued or pending automatic print counts as on its way. <see cref="ConnectionWarning"/> is set while the fiskaltrust connection is not usable (T129, FR-048).
    /// </summary>
    public static async Task<Dictionary<Guid, RegisterFiscalSummary>> LoadAsync(
        KilianDbContext db,
        IReadOnlyCollection<Register> registers,
        Func<Register, bool> printerReady,
        DateOnly today,
        DateTimeOffset now,
        TimeSpan expiry,
        FiscalCloudOptions cloud,
        CancellationToken cancellationToken)
    {
        var ids = registers.Select(r => r.Id).ToList();
        var connectionWarning = FiscalConnectionView.IsWarning(FiscalConnectionView.StatusOf(cloud, await FiscalConnectionView.ReadAsync(db, cancellationToken))) ? true : (bool?)null;
        var stateRows = await db.RegisterFiscalStates.AsNoTracking().Where(s => ids.Contains(s.RegisterId))
            .Select(s => new { s.RegisterId, s.Status, s.LastState }).ToListAsync(cancellationToken);
        var states = stateRows.ToDictionary(s => s.RegisterId, s => s.Status);
        var lastStates = stateRows.ToDictionary(s => s.RegisterId, s => s.LastState);
        var checkedStarts = (await (
            from t in db.RegisterTransactions.AsNoTracking()
            join f in db.FiscalReceipts.AsNoTracking() on t.Id equals f.TransactionId
            where ids.Contains(t.RegisterId) && t.Kind == TransactionKind.Start && f.CheckedAt != null
            select t.RegisterId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var outages = (await db.FiscalOutages.AsNoTracking().Where(o => ids.Contains(o.RegisterId) && o.EndedAt == null)
            .OrderBy(o => o.StartedAt).ToListAsync(cancellationToken))
            .GroupBy(o => o.RegisterId)
            .ToDictionary(g => g.Key, g => g.First());

        // A sale or cancellation of today whose original is neither printed nor on its way (failed, expired, none after "Ergebnis unklar"); an unknown outcome counts as printed (FR-023).
        var cutoff = now - expiry;
        var notPrinted = await (
            from t in db.RegisterTransactions.AsNoTracking()
            join d in db.RegisterDays.AsNoTracking() on t.DayId equals (Guid?)d.Id
            where ids.Contains(t.RegisterId)
                && d.Date == today
                && (t.Kind == TransactionKind.Sale || t.Kind == TransactionKind.Cancellation)
                && db.FiscalReceipts.Any(f => f.TransactionId == t.Id)
                && !db.ReceiptPrints.Any(p => p.TransactionId == t.Id
                    && (p.Variant == ReceiptPrintVariant.Original || p.Variant == ReceiptPrintVariant.OutageOriginal)
                    && (p.Outcome == ReceiptPrintOutcome.Sent
                        || p.Outcome == ReceiptPrintOutcome.Unknown
                        || ((p.Outcome == ReceiptPrintOutcome.Queued || p.Outcome == ReceiptPrintOutcome.Pending) && p.RequestedAt >= cutoff)))
            group t by t.RegisterId into g
            select new { RegisterId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RegisterId, x => x.Count, cancellationToken);

        return registers.ToDictionary(
            register => register.Id,
            register =>
            {
                outages.TryGetValue(register.Id, out var outage);
                return new RegisterFiscalSummary(
                    RegisterFiscalView.StatusName(states.TryGetValue(register.Id, out var status) ? status : RegisterFiscalStatus.NotFiscalized),
                    checkedStarts.Contains(register.Id),
                    outage?.StartedAt,
                    outage is null ? null : OutageKindName(outage.Kind),
                    printerReady(register),
                    notPrinted.GetValueOrDefault(register.Id),
                    outage is not null && RegisterFiscalView.ReportDue(outage, lastStates.GetValueOrDefault(register.Id), now) ? true : null,
                    connectionWarning);
            });
    }
}
