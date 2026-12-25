using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>A step stamp: when and by whom (contract <c>FiscalStamp</c>).</summary>
public sealed record FiscalStampResponse(DateTimeOffset At, string By);

/// <summary>The shared fiscal settings (contract <c>FiscalSettings</c>): the SCU step, and the certificate serial of the signature device.</summary>
public sealed record FiscalSettingsResponse(FiscalStampResponse? ScuRegistered, string? CertificateSerial, FiscalConnectionResponse FiscalConnection);

/// <summary>The register's receipt printer (contract <c>PrinterRef</c>).</summary>
public sealed record PrinterRefResponse(Guid Id, string Name);

public sealed record FiscalStartReceiptResponse(Guid TransactionId, string? ReceiptNumber, DateTimeOffset RecordedAt, FiscalStampResponse? Checked);

public sealed record FiscalStepsResponse(
    FiscalStampResponse? ScuRegistered,
    FiscalStampResponse? FonRegistered,
    FiscalStampResponse? StartReceiptChecked,
    FiscalStampResponse? FonDeregistered);

public sealed record FiscalYearlyReceiptResponse(Guid TransactionId, int Year, string? ReceiptNumber, FiscalStampResponse? Checked);

/// <summary>An outage (contract <c>FiscalOutage</c>).</summary>
public sealed record FiscalOutageResponse(
    Guid Id,
    string Kind,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    int AffectedCount,
    string? Cause,
    bool Over48h,
    FiscalStampResponse? Reported);

/// <summary>A DEP export (contract <c>FiscalExport</c>).</summary>
public sealed record FiscalExportResponse(
    Guid Id,
    DateOnly From,
    DateOnly To,
    string Status,
    FiscalStampResponse? Requested,
    DateTimeOffset? CompletedAt,
    bool ContentAvailable,
    string? FailureReason);

/// <summary>Everything the "Fiskalisierung" tab shows (contract <c>RegisterFiscal</c>).</summary>
public sealed record RegisterFiscalResponse(
    string Status,
    Guid? QueueId,
    string? CashBoxIdentification,
    string? CertificateSerial,
    PrinterRefResponse? ReceiptPrinter,
    int PendingCount,
    FiscalStartReceiptResponse? StartReceipt,
    FiscalStepsResponse Steps,
    IReadOnlyList<FiscalYearlyReceiptResponse> YearlyReceipts,
    IReadOnlyList<FiscalOutageResponse> Outages,
    IReadOnlyList<FiscalExportResponse> Exports,
    IReadOnlyList<string> Warnings);

/// <summary>Builds <see cref="RegisterFiscalResponse"/> from the stored rows (feature 012, research R8, R25).</summary>
public static class RegisterFiscalView
{
    private static readonly TimeSpan OutageReportDeadline = TimeSpan.FromHours(48);

    /// <summary>A ready export whose last day is older than this many days makes <c>exportDue</c> (research R9).</summary>
    public const int ExportDueDays = 92;

    /// <summary>The bit of <c>ftState</c> with which the queue reports an outage over 48 hours (research R6); stored as <c>RegisterFiscalStates.LastState</c>.</summary>
    private const long ReportDueBit = 0x04;

    /// <summary>
    /// The 48 h rule (spec FR-020, research R6): an open outage that is not reported yet is due for the report to FinanzOnline when <c>now − StartedAt</c> exceeds 48 hours, or the queue's latest
    /// state carries <c>0x04</c>. The time rule works without any response.
    /// </summary>
    public static bool ReportDue(FiscalOutage outage, long? lastState, DateTimeOffset now) =>
        outage.EndedAt is null && outage.ReportedAt is null && (now - outage.StartedAt > OutageReportDeadline || ((lastState ?? 0) & ReportDueBit) != 0);

    public static string StatusName(RegisterFiscalStatus status) => status switch
    {
        RegisterFiscalStatus.Connected => "connected",
        RegisterFiscalStatus.InOperation => "inOperation",
        RegisterFiscalStatus.Stopped => "stopped",
        _ => "notFiscalized",
    };

    public static async Task<RegisterFiscalResponse> LoadAsync(KilianDbContext db, ShopClock clock, Guid registerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().SingleAsync(r => r.Id == registerId, cancellationToken);
        var state = await db.RegisterFiscalStates.AsNoTracking().SingleOrDefaultAsync(s => s.RegisterId == registerId, cancellationToken);
        var settings = await db.FiscalSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var printer = register.ReceiptPrinterId is { } printerId
            ? await db.Printers.AsNoTracking().Where(p => p.Id == printerId).Select(p => new PrinterRefResponse(p.Id, p.Name)).SingleOrDefaultAsync(cancellationToken)
            : null;

        var special = await (
            from t in db.RegisterTransactions.AsNoTracking()
            join f in db.FiscalReceipts.AsNoTracking() on t.Id equals f.TransactionId
            where t.RegisterId == registerId && (t.Kind == TransactionKind.Start || t.Kind == TransactionKind.Yearly)
            orderby t.Number
            select new { t.Id, t.Kind, t.RecordedAt, f.ReceiptIdentification, f.CheckedAt, f.CheckedByName }).ToListAsync(cancellationToken);
        var start = special.FirstOrDefault(s => s.Kind == TransactionKind.Start);
        var yearly = special.Where(s => s.Kind == TransactionKind.Yearly).ToList();

        var outages = await db.FiscalOutages.AsNoTracking().Where(o => o.RegisterId == registerId)
            .OrderByDescending(o => o.StartedAt).Take(50).ToListAsync(cancellationToken);
        var exports = await db.FiscalExports.AsNoTracking().Where(e => e.RegisterId == registerId)
            .OrderByDescending(e => e.RequestedAt).Take(20)
            .Select(e => new { e.Id, e.From, e.To, e.Status, e.RequestedAt, e.RequestedByName, e.CompletedAt, HasContent = e.Content != null, e.FailureReason })
            .ToListAsync(cancellationToken);

        var warnings = new List<string>();
        if (start is not null && start.CheckedAt is null)
        {
            warnings.Add("startReceiptUnchecked");
        }

        if (yearly.Any(y => y.CheckedAt is null))
        {
            warnings.Add("yearlyReceiptUnchecked");
        }

        if (outages.Any(o => ReportDue(o, state?.LastState, now)))
        {
            warnings.Add("outageOver48h");
        }

        if (await db.TaxRates.AsNoTracking().AnyAsync(r => r.IsActive && r.RksvCategory == null, cancellationToken))
        {
            warnings.Add("missingRksvCategory");
        }

        if (register.ReceiptPrinterId is null)
        {
            warnings.Add("noReceiptPrinter");
        }

        var company = await db.CompanyProfile.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (company is null || company.Name.Length == 0 || company.Street.Length == 0 || company.PostalCode.Length == 0 || company.Town.Length == 0)
        {
            warnings.Add("companyProfileIncomplete");
        }

        if (settings?.ScuRegisteredAt is null)
        {
            warnings.Add("scuStepMissing");
        }

        // Research R9: the last ready export covers up to a day more than 92 days ago (§ 7 Abs 3 RKSV, quarterly backup). A register that never exported is due once its start receipt is older.
        var today = clock.Today(now);
        var lastExported = await db.FiscalExports.AsNoTracking().Where(e => e.RegisterId == registerId && (e.Status == FiscalExportStatus.Ready || e.Status == FiscalExportStatus.ExternalPortal))
            .Select(e => (DateOnly?)e.To).MaxAsync(cancellationToken);
        if (lastExported is { } exportedTo ? exportedTo < today.AddDays(-ExportDueDays) : start is not null && clock.Today(start.RecordedAt) < today.AddDays(-ExportDueDays))
        {
            warnings.Add("exportDue");
        }

        return new RegisterFiscalResponse(
            StatusName(state?.Status ?? RegisterFiscalStatus.NotFiscalized),
            register.FiscalQueueId,
            register.CashBoxIdentification,
            state?.CertificateSerial,
            printer,
            state?.PendingCount ?? 0,
            start is null ? null : new FiscalStartReceiptResponse(start.Id, start.ReceiptIdentification, start.RecordedAt, Stamp(start.CheckedAt, start.CheckedByName)),
            new FiscalStepsResponse(
                Stamp(settings?.ScuRegisteredAt, settings?.ScuRegisteredByName),
                Stamp(register.FonRegisteredAt, register.FonRegisteredByName),
                start is null ? null : Stamp(start.CheckedAt, start.CheckedByName),
                Stamp(register.FonDeregisteredAt, register.FonDeregisteredByName)),
            yearly.Select(y => new FiscalYearlyReceiptResponse(y.Id, YearOf(clock.Today(y.RecordedAt)), y.ReceiptIdentification, Stamp(y.CheckedAt, y.CheckedByName))).ToList(),
            outages.Select(o => new FiscalOutageResponse(
                o.Id,
                o.Kind == FiscalOutageKind.DeviceFailed ? "deviceFailed" : "middlewareUnreachable",
                o.StartedAt,
                o.EndedAt,
                o.AffectedCount,
                o.Cause,
                (o.EndedAt ?? now) - o.StartedAt > OutageReportDeadline,
                Stamp(o.ReportedAt, o.ReportedByName))).ToList(),
            exports.Select(e => new FiscalExportResponse(
                e.Id,
                e.From,
                e.To,
                FiscalExportService.StatusName(e.Status),
                Stamp(e.RequestedAt, e.RequestedByName),
                e.CompletedAt,
                e.HasContent,
                e.FailureReason)).ToList(),
            warnings);
    }

    /// <summary>The year a yearly receipt belongs to: recorded in December it is that year's, recorded later (caught up in the new year) the year before.</summary>
    private static int YearOf(DateOnly recorded) => recorded.Month == 12 ? recorded.Year : recorded.Year - 1;

    private static FiscalStampResponse? Stamp(DateTimeOffset? at, string? by) => at is { } value ? new FiscalStampResponse(value, by ?? string.Empty) : null;
}
