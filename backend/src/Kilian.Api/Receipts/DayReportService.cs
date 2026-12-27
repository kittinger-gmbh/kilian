using System.Globalization;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Kilian.Api.Pos;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Receipts;

/// <summary>
/// Prints the day report ("Tagesbericht", feature 012, T108; spec FR-029, research R25): an unsigned printout of a closing's stored figures and counted denominations on the register's
/// receipt printer. It is rendered with the receipt renderer (<see cref="ReceiptKind.DayReport"/>) and sent as a <c>Receipt</c> print job named <c>KILIAN &lt;jobId&gt; T &lt;yyyy-MM-dd&gt; &lt;Kassa&gt;</c>.
/// It is not signed, has no <c>ReceiptPrints</c> row (that table is the receipt record of seven years) and never undoes a closing: a failed print is an outcome, logged as
/// <c>DayReportPrint {RegisterId} {Date} {Outcome} {Reason}</c> and returned. Nothing here runs inside a database transaction.
/// </summary>
public sealed class DayReportService(KilianDbContext db, PrintJobService jobs, ShopClock clock, ILoggerFactory loggers)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The result of a print: <see cref="NoPrinter"/> when the register has no receipt printer (the outcome is then <c>failed</c>/<c>printerUnavailable</c>).</summary>
    public sealed record Printed(bool NoPrinter, PrintOutcomeResponse Outcome);

    /// <summary>The latest closing of the closed day <paramref name="date"/> of the register that was not reopened, with its date; <c>null</c> when the day is open, unknown or has none.</summary>
    public async Task<(RegisterDayClosing Closing, DateOnly Date)?> FindClosedAsync(Guid registerId, DateOnly date, CancellationToken cancellationToken)
    {
        var row = await (
            from closing in db.RegisterDayClosings.AsNoTracking()
            join day in db.RegisterDays.AsNoTracking() on closing.DayId equals day.Id
            where closing.RegisterId == registerId && day.Date == date && day.Status == DayStatus.Closed && closing.ReopenedAt == null
            orderby closing.ClosedAt descending, closing.Id descending
            select new { Closing = closing, day.Date }).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.Closing, row.Date);
    }

    /// <summary>Renders the report of <paramref name="closing"/> and prints it on the register's receipt printer; waits for the outcome like a label print.</summary>
    public async Task<Printed> PrintAsync(RegisterDayClosing closing, DateOnly date, string actorId, CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().Where(r => r.Id == closing.RegisterId)
            .Select(r => new { r.Name, r.ReceiptPrinterId }).FirstAsync(cancellationToken);
        if (register.ReceiptPrinterId is not { } printerId)
        {
            return Finish(closing.RegisterId, date, true, new PrintOutcomeResponse("failed", "printerUnavailable"));
        }

        var model = await LoadModelAsync(closing, date, register.Name, cancellationToken);
        var jobId = Guid.CreateVersion7();
        var documentName = $"KILIAN {jobId:D} T {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {register.Name}";
        var result = await jobs.PrintReceiptAsync(jobId, printerId, [ReceiptRenderer.Render(model).ToPbm()], documentName, actorId, cancellationToken);
        var outcome = result.Refusal is not null
            ? new PrintOutcomeResponse("failed", "printerUnavailable")
            : result.Outcome switch
            {
                "sent" => new PrintOutcomeResponse("sent", null),
                "unknown" => new PrintOutcomeResponse("unknown", null),
                _ => new PrintOutcomeResponse("failed", result.Reason ?? "printerError"),
            };
        return Finish(closing.RegisterId, date, false, outcome);
    }

    private Printed Finish(Guid registerId, DateOnly date, bool noPrinter, PrintOutcomeResponse outcome)
    {
        loggers.CreateLogger("Kilian.Api.Receipts").LogInformation(
            "DayReportPrint {RegisterId} {Date} {Outcome} {Reason}",
            registerId,
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            outcome.Outcome,
            outcome.Reason ?? "-");
        return new Printed(noPrinter, outcome);
    }

    /// <summary>
    /// The model of the report from stored data only: the closing's figures snapshot, time, name and denominations, the company of the current profile version and the register's name. The numbers of deposits and
    /// withdrawals are counted from the day's transactions up to the closing's last number (the snapshot holds only their sums).
    /// </summary>
    internal async Task<ReceiptModel> LoadModelAsync(RegisterDayClosing closing, DateOnly date, string registerName, CancellationToken cancellationToken)
    {
        var figures = DayClosingResponse.From(closing, date, false).Figures;
        var counts = await db.RegisterTransactions.AsNoTracking()
            .Where(t => t.DayId == closing.DayId && t.Number <= closing.LastNumber && (t.Kind == TransactionKind.Deposit || t.Kind == TransactionKind.Withdrawal))
            .GroupBy(t => t.Kind)
            .Select(g => new { Kind = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var versionId = await FiscalGate.CurrentProfileVersionAsync(db, cancellationToken);
        var companyName = versionId is { } current
            ? await db.CompanyProfileVersions.AsNoTracking().Where(v => v.Id == current).Select(v => v.Name).FirstOrDefaultAsync(cancellationToken) ?? string.Empty
            : string.Empty;
        return new ReceiptModel
        {
            Kind = ReceiptKind.DayReport,
            Company = new ReceiptCompany { Name = companyName },
            RegisterName = registerName,
            Moment = clock.ToShopTime(closing.ClosedAt),
            DayReport = new DayReportData
            {
                Date = date,
                ClosedAt = clock.ToShopTime(closing.ClosedAt),
                ClosedBy = closing.ClosedByName,
                OpeningBalance = figures.OpeningBalance,
                SalesCount = figures.SalesCount,
                GrossTurnover = figures.GrossTurnover,
                ClearingTotal = figures.ClearingTotal,
                CashTurnover = figures.CashTurnover,
                CardTurnover = figures.CardTurnover,
                ReturnsTotal = figures.ReturnsTotal,
                CancellationsCount = figures.CancellationsCount,
                CancellationsTotal = figures.CancellationsTotal,
                DiscountsTotal = figures.DiscountsTotal,
                DepositsCount = counts.FirstOrDefault(c => c.Kind == TransactionKind.Deposit)?.Count ?? 0,
                Deposits = figures.Deposits,
                WithdrawalsCount = counts.FirstOrDefault(c => c.Kind == TransactionKind.Withdrawal)?.Count ?? 0,
                Withdrawals = figures.Withdrawals,
                TaxTotals = figures.TaxTotals.Select(t => new DayReportTax(t.TaxRate, t.Gross)).ToList(),
                Expected = closing.Expected,
                Counted = closing.Counted,
                Denominations = ParseDenominations(closing.Denominations),
            },
        };
    }

    /// <summary>The stored denominations (non-zero counts) largest value first; <c>null</c> when none were stored or the JSON is unreadable.</summary>
    internal static List<DayReportDenomination>? ParseDenominations(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var rows = JsonSerializer.Deserialize<List<DayReportDenomination>>(json, Json);
            return rows is { Count: > 0 } ? rows.Where(r => r.Count > 0).OrderByDescending(r => r.Value).ToList() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
