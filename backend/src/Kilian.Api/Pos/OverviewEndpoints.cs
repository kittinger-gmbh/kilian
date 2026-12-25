using System.Globalization;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Registers;
using Kilian.Api.Stock;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The <c>RegisterOverview.day</c> member: the selected business day with its status and figures (FR-036, FR-042).</summary>
public sealed record RegisterOverviewDay(
    DateOnly Date,
    string Status,
    DayFiguresResponse Figures,
    Guid? ClosingId,
    bool CanReopen);

/// <summary>
/// The <c>RegisterOverview</c> schema: the register with its cash balance and day status, the selected day (the open day, or the latest
/// one, or the day of <c>date</c>) with its figures, and one page of its transactions, newest first.
/// </summary>
public sealed record RegisterOverviewResponse(
    RegisterResponse Register,
    decimal Balance,
    string DayStatus,
    RegisterOverviewDay? Day,
    IReadOnlyList<RegisterTransactionSummary> Transactions,
    int Page,
    int TotalCount);

/// <summary>
/// The register overview (<c>getRegisterOverview</c>, contract; US3): <c>GET /api/pos/registers/{id}/overview?date=yyyy-MM-dd&amp;page=n&amp;group=receipts|cashMovements</c>.
/// Without <c>date</c> the open day is shown, else the latest day of the register; with <c>date</c> that day (no day → <c>day</c> is
/// <c>null</c>). Transactions are paged with 50 per page, newest first. A closing (later phase) is reopened only from today's latest closing.
/// </summary>
public static class OverviewEndpoints
{
    /// <summary>Transactions per page (contract).</summary>
    public const int PageSize = 50;

    /// <summary>The <c>group</c> value for sales and cancellations.</summary>
    public const string GroupReceipts = "receipts";

    /// <summary>The <c>group</c> value for deposits and withdrawals.</summary>
    public const string GroupCashMovements = "cashMovements";

    private const string ProblemJson = "application/problem+json";

    /// <summary>Maps <c>getRegisterOverview</c> on the register group of the point of sale.</summary>
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/overview", GetOverview)
            .WithName("getRegisterOverview")
            .WithSummary("Balance, day status, figures and transactions of the open (or latest) day")
            .Produces<RegisterOverviewResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PosSell);

    private static async Task<IResult> GetOverview(
        Guid id,
        string? date,
        int? page,
        string? group,
        KilianDbContext db,
        Printers.PrinterPresence presence,
        Microsoft.Extensions.Options.IOptions<Receipts.ReceiptAutoPrintOptions> receiptOptions,
        Microsoft.Extensions.Options.IOptions<Fiscal.FiscalCloudOptions> cloud,
        ShopClock clock,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        DateOnly? requested = null;
        if (date is not null)
        {
            if (DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                requested = parsed;
            }
            else
            {
                errors["date"] = ["invalid"];
            }
        }

        if (page is < 1)
        {
            errors["page"] = ["invalid"];
        }

        if (group is not null && group is not (GroupReceipts or GroupCashMovements))
        {
            errors["group"] = ["invalid"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        return await BuildAsync(db, presence, receiptOptions.Value.Expiry, cloud.Value, id, requested, page ?? 1, clock, time, cancellationToken, group) is { } overview
            ? Results.Ok(overview)
            : Preconditions.NotFound();
    }

    /// <summary>The overview of a register (the open day, the latest one, or the one of <paramref name="requested"/>); <c>null</c> when the register does not exist.</summary>
    internal static async Task<RegisterOverviewResponse?> BuildAsync(
        KilianDbContext db,
        Printers.PrinterPresence presence,
        TimeSpan receiptExpiry,
        Fiscal.FiscalCloudOptions cloud,
        Guid id,
        DateOnly? requested,
        int page,
        ShopClock clock,
        TimeProvider time,
        CancellationToken cancellationToken,
        string? group = null)
    {
        var register = await db.Registers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (register is null)
        {
            return null;
        }

        var location = await db.StockLocations.AsNoTracking().Where(l => l.Id == register.LocationId)
            .Select(l => new LocationRef(l.Id, l.Name, l.IsActive)).SingleAsync(cancellationToken);
        var account = ProceedsAccountRef.From(await db.ProceedsAccounts.AsNoTracking().SingleAsync(a => a.Id == register.AccountId, cancellationToken));
        var state = await db.RegisterStates.AsNoTracking().SingleAsync(s => s.RegisterId == id, cancellationToken);
        var today = clock.Today(time.GetUtcNow());
        RegisterDay? openDay = state.OpenDayId is { } openId
            ? await db.RegisterDays.AsNoTracking().FirstOrDefaultAsync(d => d.Id == openId, cancellationToken)
            : null;
        var todayDay = await db.RegisterDays.AsNoTracking().FirstOrDefaultAsync(d => d.RegisterId == id && d.Date == today, cancellationToken);
        var receiptPrinter = await ReceiptPrinterRef.LoadAsync(db, presence, register.ReceiptPrinterId, cancellationToken);
        var fiscal = (await Fiscal.RegisterFiscalSummary.LoadAsync(
            db, [register], _ => receiptPrinter?.Status == "ready", today, time.GetUtcNow(), receiptExpiry, cloud, cancellationToken))[register.Id];
        var registerResponse = RegisterResponse.From(
            register,
            location,
            account,
            state,
            openDay,
            todayDay,
            today,
            fiscal,
            receiptPrinter: receiptPrinter);

        RegisterDay? day = requested is { } wanted
            ? await db.RegisterDays.AsNoTracking().FirstOrDefaultAsync(d => d.RegisterId == id && d.Date == wanted, cancellationToken)
            : openDay ?? await db.RegisterDays.AsNoTracking().Where(d => d.RegisterId == id).OrderByDescending(d => d.Date)
                .FirstOrDefaultAsync(cancellationToken);

        RegisterOverviewDay? dayBody = null;
        var transactions = new List<RegisterTransactionSummary>();
        var totalCount = 0;
        if (day is not null)
        {
            var figures = await DayFigures.LoadAsync(db, day.Id, cancellationToken);
            var latestClosing = await db.RegisterDayClosings.AsNoTracking().Where(c => c.DayId == day.Id)
                .OrderByDescending(c => c.ClosedAt).FirstOrDefaultAsync(cancellationToken);
            var canReopen = day.Status == DayStatus.Closed && day.Date == today && latestClosing is { ReopenedAt: null };
            dayBody = new RegisterOverviewDay(
                day.Date,
                day.Status == DayStatus.Open ? "open" : "closed",
                figures,
                latestClosing?.Id,
                canReopen);

            var dayRows = db.RegisterTransactions.AsNoTracking().Where(t => t.DayId == day.Id);
            dayRows = group switch
            {
                GroupReceipts => dayRows.Where(t => t.Kind == TransactionKind.Sale || t.Kind == TransactionKind.Cancellation),
                GroupCashMovements => dayRows.Where(t => t.Kind == TransactionKind.Deposit || t.Kind == TransactionKind.Withdrawal),
                _ => dayRows,
            };
            totalCount = await dayRows.CountAsync(cancellationToken);
            var rows = await dayRows
                .OrderByDescending(t => t.Number)
                .Skip((page - 1) * PageSize)
                .Take(PageSize)
                .ToListAsync(cancellationToken);
            transactions = await RegisterTransactionSummary.ForRowsAsync(db, rows, cancellationToken);
        }

        return new RegisterOverviewResponse(
            registerResponse,
            state.Balance,
            registerResponse.DayStatus,
            dayBody,
            transactions,
            page,
            totalCount);
    }
}
