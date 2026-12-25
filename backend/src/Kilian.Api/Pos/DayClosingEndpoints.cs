using System.Globalization;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Receipts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>Request of <c>closeDay</c> (contract <c>DayClosingInput</c>); nullable so that a missing value reaches the validation as <c>required</c>.</summary>
public sealed record DayClosingInput(decimal? Counted, int? ExpectedLastNumber, bool? PrintReport = null, IReadOnlyList<Denomination>? Denominations = null);

/// <summary>One counted denomination of the closing (contract <c>Denomination</c>, feature 012 research R25): the euro value of 010's denomination list and how many were counted (0 to 9999).</summary>
public sealed record Denomination(decimal Value, int Count);

/// <summary>
/// The monthly or yearly receipt recorded with a closing (contract <c>ClosingPeriodReceipt</c>, spec FR-037): <see cref="Kind"/> is <c>monthly</c> or <c>yearly</c>, <see cref="Month"/> the first day of the
/// month it is for, <see cref="ReceiptPrint"/> its automatic print to follow with <c>getReceiptPrint</c> (<c>null</c> when the register has no receipt printer).
/// </summary>
public sealed record ClosingPeriodReceipt(string Kind, DateOnly Month, Guid TransactionId, ReceiptPrintRef? ReceiptPrint);

/// <summary>The <c>DayClosing</c> schema: one closing of a business day with its figures snapshot.</summary>
public sealed record DayClosingResponse(
    Guid Id,
    DateOnly Date,
    decimal Counted,
    decimal Expected,
    int LastNumber,
    DayFiguresResponse Figures,
    DateTimeOffset ClosedAt,
    string ClosedBy,
    DateTimeOffset? ReopenedAt,
    string? ReopenedBy,
    bool CanReopen,
    ClosingNullReceipt? NullReceipt = null,
    PrintOutcomeResponse? DayReport = null,
    ClosingPeriodReceipt? PeriodReceipt = null)
{
    private static readonly JsonSerializerOptions SnapshotOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The JSON stored in <c>RegisterDayClosings.Figures</c> (FR-042).</summary>
    public static string Snapshot(DayFiguresResponse figures) => JsonSerializer.Serialize(figures, SnapshotOptions);

    /// <summary>
    /// The response of a stored closing of the day dated <paramref name="date"/>; <paramref name="canReopen"/> is decided by the caller
    /// (see <see cref="DayClosingEndpoints.CanReopen"/>).
    /// </summary>
    public static DayClosingResponse From(RegisterDayClosing closing, DateOnly date, bool canReopen)
    {
        var figures = JsonSerializer.Deserialize<DayFiguresResponse>(closing.Figures, SnapshotOptions)
            ?? throw new InvalidOperationException("The figures snapshot of a closing is empty.");
        return new DayClosingResponse(
            closing.Id,
            date,
            closing.Counted,
            closing.Expected,
            closing.LastNumber,
            figures.TaxTotals is null ? figures with { TaxTotals = [] } : figures,
            closing.ClosedAt,
            closing.ClosedByName,
            closing.ReopenedAt,
            closing.ReopenedByName,
            canReopen);
    }
}

/// <summary>
/// The outcome of the null receipt a closing tried during a device failure (contract <c>ClosingNullReceipt</c>, spec FR-019): <c>ended</c> (signed, the outage is over), <c>failed</c> (still answered
/// with the device failure, the outage stays open), <c>pending</c> (no answer within the wait, signed later) or <c>refused</c> (not recorded; <see cref="Reason"/> is the refusal code).
/// </summary>
public sealed record ClosingNullReceipt(Guid? TransactionId, string Outcome, string? Reason = null);

/// <summary>The <c>DayClosingPage</c> schema: one page of closings, newest first.</summary>
public sealed record DayClosingPageResponse(IReadOnlyList<DayClosingResponse> Items, int Page, int TotalCount);

/// <summary>
/// The day closing of a register (<c>closeDay</c>, <c>reopenDay</c>, <c>listDayClosings</c>; US2, research R5, FR-037 to FR-044). Closing
/// and reopening run under the register's state lock (register, then state) like every transaction, so a closing and a sale are strictly
/// ordered: the sale first makes the closing answer <c>lastNumberChanged</c>, the closing first makes the sale answer <c>dayClosed</c>.
/// </summary>
public static class DayClosingEndpoints
{
    /// <summary>Closings per page (contract).</summary>
    public const int PageSize = 50;

    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.Pos";
    private const int MaxBodyBytes = 16 * 1024;

    private sealed record CloseOutcome(IResult? Refusal, DayClosingResponse? Closing, bool CurrentOverview, DateOnly? Date);

    /// <summary>Maps the closing operations on the register group of the point of sale.</summary>
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/closings", ListClosings)
            .WithName("listDayClosings")
            .WithSummary("The closings of the register, newest first")
            .Produces<DayClosingPageResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/{id:guid}/closings", CloseDay)
            .WithName("closeDay")
            .WithSummary("Close the register's open business day (today's or an earlier one)")
            .Produces<DayClosingResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(DayClosingInput)))
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/{id:guid}/closings/{date}/day-report-prints", PrintDayReport)
            .WithName("printDayReport")
            .WithSummary("Print the day report of a closed day again (\"Tagesbericht drucken\", spec FR-029)")
            .Produces<PrintOutcomeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<Fiscal.FiscalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/{id:guid}/closings/{closingId:guid}/reopen", ReopenDay)
            .WithName("reopenDay")
            .WithSummary("Reopen today's closing (Tag wieder öffnen)")
            .Produces<DayClosingResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireAuthorization(Permissions.PosSell);
    }

    /// <summary>
    /// Whether "Tag wieder öffnen" is offered for a closing (contract <c>DayClosing.canReopen</c>): it is the register's latest closing,
    /// not reopened yet, its day is today (shop clock) and the register has no open day. The same rule <c>reopenDay</c> enforces.
    /// </summary>
    public static bool CanReopen(RegisterDayClosing closing, DateOnly date, Guid? latestClosingId, Guid? openDayId, DateOnly today) =>
        closing.Id == latestClosingId && closing.ReopenedAt is null && openDayId is null && date == today;

    private static async Task<IResult> ListClosings(
        Guid id,
        int? page,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (page is < 1)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["page"] = ["invalid"] });
        }

        if (!await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        var query = db.RegisterDayClosings.AsNoTracking().Where(c => c.RegisterId == id);
        var totalCount = await query.CountAsync(cancellationToken);
        var latestClosingId = await query.OrderByDescending(c => c.ClosedAt).ThenByDescending(c => c.Id)
            .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(cancellationToken);
        var openDayId = await db.RegisterStates.AsNoTracking().Where(s => s.RegisterId == id)
            .Select(s => s.OpenDayId).SingleAsync(cancellationToken);
        var today = clock.Today(time.GetUtcNow());
        var rows = await (
            from closing in query
            join day in db.RegisterDays.AsNoTracking() on closing.DayId equals day.Id
            orderby closing.ClosedAt descending, closing.Id descending
            select new { Closing = closing, day.Date })
            .Skip(((page ?? 1) - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        return Results.Ok(new DayClosingPageResponse(
            rows.Select(row => DayClosingResponse.From(
                row.Closing,
                row.Date,
                CanReopen(row.Closing, row.Date, latestClosingId, openDayId, today))).ToList(),
            page ?? 1,
            totalCount));
    }

    private static async Task<IResult> CloseDay(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        Fiscal.FiscalNotifier fiscal,
        Receipts.ReceiptPrintService prints,
        DayReportService reports,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var counted = JsonBody.GetDecimal(root, "counted");
        var expectedLastNumber = JsonBody.GetDecimal(root, "expectedLastNumber");
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (counted is not { } value)
        {
            errors["counted"] = ["required"];
        }
        else if (value < 0m)
        {
            errors["counted"] = ["negative"];
        }
        else if (decimal.Round(value, 2) != value)
        {
            errors["counted"] = ["tooManyDecimals"];
        }

        if (expectedLastNumber is not { } lastValue)
        {
            errors["expectedLastNumber"] = ["required"];
        }
        else if (lastValue < 0m || lastValue != decimal.Truncate(lastValue) || lastValue > int.MaxValue)
        {
            errors["expectedLastNumber"] = ["invalid"];
        }

        var printReport = JsonBody.GetBoolean(root, "printReport") ?? false;
        var denominations = ParseDenominations(root, counted, errors);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var amount = counted!.Value;
        var last = (int)expectedLastNumber!.Value;
        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var nullReceipt = await TryNullReceiptAsync(id, actor, db, time, clock, logger, fiscal, prints, cancellationToken);
        Fiscal.FiscalNotice? periodNotice = null;
        DateOnly? periodMonth = null;
        RegisterDayClosing? stored = null;
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            periodNotice = null;
            periodMonth = null;
            stored = null;

            if (await RegisterLedger.LockAsync(db, id, cancellationToken) is not { } locked)
            {
                return new CloseOutcome(Preconditions.NotFound(), null, false, null);
            }

            var state = locked.State;
            if (state.OpenDayId is not { } openId)
            {
                return new CloseOutcome(PosRefusal.Of(PosRefusal.NoOpenDay), null, false, null);
            }

            if (await db.CardPayments.AnyAsync(p => p.RegisterId == id && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), cancellationToken))
            {
                return new CloseOutcome(PosRefusal.Of(PosRefusal.CardPaymentRunning), null, false, null);
            }

            var day = await db.RegisterDays.SingleAsync(d => d.Id == openId, cancellationToken);
            var figures = await DayFigures.LoadAsync(db, day.Id, cancellationToken);
            if (figures.LastNumber != last)
            {
                return new CloseOutcome(null, null, true, null);
            }

            if (amount != state.Balance)
            {
                return new CloseOutcome(
                    PosRefusal.Of(PosRefusal.CountMismatch, new Dictionary<string, object?>
                    {
                        ["expected"] = state.Balance,
                        ["counted"] = amount,
                        ["difference"] = amount - state.Balance,
                    }),
                    null,
                    false,
                    null);
            }

            var now = time.GetUtcNow();
            var closing = new RegisterDayClosing
            {
                DayId = day.Id,
                RegisterId = id,
                Counted = amount,
                Expected = state.Balance,
                LastNumber = figures.LastNumber,
                Figures = DayClosingResponse.Snapshot(figures),
                ClosedAt = now,
                ClosedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
                ClosedByName = actor.DisplayName,
                Denominations = denominations,
            };
            db.RegisterDayClosings.Add(closing);
            day.Status = DayStatus.Closed;
            state.OpenDayId = null;

            // Feature 012 (research R7, T097): the closing of a month's last calendar day also records that month's receipt, in the same transaction (register, state, fiscal state).
            var fiscalState = await db.LockAsync<Fiscal.RegisterFiscalState>(id, cancellationToken);
            var recordedPeriod = await Fiscal.PeriodReceipts.RecordInTransactionAsync(db, clock, locked.Register, state, fiscalState, now, closingDay: true, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            periodNotice = recordedPeriod;
            periodMonth = recordedPeriod is null ? null : fiscalState?.LastPeriodReceiptMonth;
            stored = closing;
            // The new closing is the latest one (the state lock orders closings), the register has no open day now.
            return new CloseOutcome(null, DayClosingResponse.From(closing, day.Date, day.Date == clock.Today(now)), false, day.Date);
        }, cancellationToken);

        if (outcome.CurrentOverview)
        {
            var overview = await OverviewEndpoints.BuildAsync(
                db,
                context.RequestServices.GetRequiredService<Printers.PrinterPresence>(),
                context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Receipts.ReceiptAutoPrintOptions>>().Value.Expiry,
                context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Fiscal.FiscalCloudOptions>>().Value,
                id,
                null,
                1,
                clock,
                time,
                cancellationToken);
            PosLog.Refused(logger, id, PosRefusal.LastNumberChanged);
            return PosRefusal.Of(PosRefusal.LastNumberChanged, new Dictionary<string, object?> { ["overview"] = overview });
        }

        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(logger, id, code);
            }

            return refusal;
        }

        await fiscal.NotifyAsync(periodNotice, cancellationToken);
        PosLog.DayClosed(logger, id, outcome.Date!.Value);
        var periodReceipt = periodMonth is { } month ? await PeriodReceiptOfAsync(db, id, month, cancellationToken) : null;

        // Spec FR-029: the day report is printed after the commit and waited for like a label print; whatever comes of it, the closing stands.
        PrintOutcomeResponse? dayReport = null;
        if (printReport && stored is not null)
        {
            dayReport = (await reports.PrintAsync(stored, outcome.Date.Value, actor.Id, cancellationToken)).Outcome;
        }

        var created = outcome.Closing! with { NullReceipt = nullReceipt, DayReport = dayReport, PeriodReceipt = periodReceipt };
        return Results.Created($"/api/pos/registers/{id}/closings/{created.Id}", created);
    }

    /// <summary>The newest monthly or yearly receipt of the register with its automatic print, as <c>periodReceipt</c> of the closing that recorded it; <c>null</c> when it cannot be found.</summary>
    private static async Task<ClosingPeriodReceipt?> PeriodReceiptOfAsync(KilianDbContext db, Guid registerId, DateOnly month, CancellationToken cancellationToken)
    {
        var receipt = await db.RegisterTransactions.AsNoTracking()
            .Where(t => t.RegisterId == registerId && (t.Kind == TransactionKind.Monthly || t.Kind == TransactionKind.Yearly))
            .OrderByDescending(t => t.Number).Select(t => new { t.Id, t.Kind }).FirstOrDefaultAsync(cancellationToken);
        if (receipt is null)
        {
            return null;
        }

        var print = await db.ReceiptPrints.AsNoTracking().Where(p => p.TransactionId == receipt.Id && p.Automatic)
            .OrderBy(p => p.RequestedAt).FirstOrDefaultAsync(cancellationToken);
        return new ClosingPeriodReceipt(receipt.Kind == TransactionKind.Yearly ? "yearly" : "monthly", month, receipt.Id, print is null ? null : ReceiptPrintRef.From(print));
    }

    /// <summary>The denominations of 010's list, in euro (500 down to 0.01).</summary>
    private static readonly decimal[] DenominationValues = [500m, 200m, 100m, 50m, 20m, 10m, 5m, 2m, 1m, 0.50m, 0.20m, 0.10m, 0.05m, 0.02m, 0.01m];

    /// <summary>
    /// The optional <c>denominations</c> of a closing (research R25), validated: an array of <c>{ value, count }</c> with a value of 010's list (<c>invalidValue</c> otherwise), a count from 0 to 9999 (<c>invalidCount</c>), each
    /// value once (<c>invalid</c> for a malformed entry or a repeated value), and the sum equal to <c>counted</c> (<c>sumMismatch</c>). Returns the JSON to store (only the non-zero counts, largest value first), or <c>null</c> when
    /// none were sent or every count is zero.
    /// </summary>
    private static string? ParseDenominations(JsonElement root, decimal? counted, Dictionary<string, string[]> errors)
    {
        if (!root.TryGetProperty("denominations", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        string? error = null;
        var rows = new List<Denomination>();
        if (element.ValueKind != JsonValueKind.Array)
        {
            error = "invalid";
        }
        else
        {
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.Number || !valueElement.TryGetDecimal(out var value)
                    || !item.TryGetProperty("count", out var countElement) || countElement.ValueKind != JsonValueKind.Number || !countElement.TryGetDecimal(out var count))
                {
                    error ??= "invalid";
                    continue;
                }

                if (!DenominationValues.Contains(value))
                {
                    error ??= "invalidValue";
                }
                else if (count != decimal.Truncate(count) || count < 0m || count > 9999m)
                {
                    error ??= "invalidCount";
                }
                else if (rows.Any(r => r.Value == value))
                {
                    error ??= "invalid";
                }
                else
                {
                    rows.Add(new Denomination(value, (int)count));
                }
            }
        }

        if (error is null && counted is { } total && rows.Sum(r => r.Value * r.Count) != total)
        {
            error = "sumMismatch";
        }

        if (error is not null)
        {
            errors["denominations"] = [error];
            return null;
        }

        var stored = rows.Where(r => r.Count > 0).OrderByDescending(r => r.Value).ToList();
        return stored.Count == 0 ? null : JsonSerializer.Serialize(stored, DenominationJson);
    }

    private static readonly JsonSerializerOptions DenominationJson = new(JsonSerializerDefaults.Web);

    private static async Task<IResult> PrintDayReport(
        Guid id,
        string date,
        HttpContext context,
        KilianDbContext db,
        DayReportService reports,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            || await reports.FindClosedAsync(id, day, cancellationToken) is not { } found)
        {
            return Preconditions.NotFound();
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var printed = await reports.PrintAsync(found.Closing, found.Date, actor.Id, cancellationToken);
        return printed.NoPrinter ? PosRefusal.Of(PosRefusal.NoReceiptPrinter) : Results.Ok(printed.Outcome);
    }

    /// <summary>
    /// Spec FR-019: before a closing, while the register has an open outage of kind <c>DeviceFailed</c>, try a null receipt (<see cref="SpecialReceiptRecorder.RecordNullAsync"/>) in its own transaction,
    /// outside the closing's, and report what came of it (waiting at most the 3 s of FR-021 for the signature). The closing goes on whatever the outcome (device failure is no reason to keep the
    /// day open). 013's refusal while a card payment runs comes first: with one running nothing is attempted and the closing answers <c>cardPaymentRunning</c> itself. Whether the closing
    /// succeeds is not known yet, so a closing that is refused afterwards (<c>countMismatch</c>, <c>lastNumberChanged</c>) may have tried a null receipt: harmless, it just ends the outage earlier.
    /// </summary>
    private static async Task<ClosingNullReceipt?> TryNullReceiptAsync(
        Guid registerId,
        CurrentUser actor,
        KilianDbContext db,
        TimeProvider time,
        ShopClock clock,
        ILogger logger,
        Fiscal.FiscalNotifier fiscal,
        Receipts.ReceiptPrintService prints,
        CancellationToken cancellationToken)
    {
        var deviceFailed = await db.FiscalOutages.AsNoTracking()
            .AnyAsync(o => o.RegisterId == registerId && o.EndedAt == null && o.Kind == Fiscal.FiscalOutageKind.DeviceFailed, cancellationToken);
        if (!deviceFailed
            || await db.CardPayments.AsNoTracking().AnyAsync(p => p.RegisterId == registerId && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), cancellationToken))
        {
            return null;
        }

        var recorded = await SpecialReceiptRecorder.RecordNullAsync(registerId, Guid.CreateVersion7(), actor, db, time, clock, logger, fiscal, cancellationToken);
        if (recorded.Refusal is { } refusal)
        {
            return new ClosingNullReceipt(null, "refused", PosRefusal.CodeOf(refusal));
        }

        var transactionId = recorded.TransactionId!.Value;
        var recordedAt = await db.RegisterTransactions.AsNoTracking().Where(t => t.Id == transactionId).Select(t => t.RecordedAt).FirstAsync(cancellationToken);
        var status = await prints.WaitForSignatureAsync(transactionId, recordedAt, cancellationToken);
        if (status is Fiscal.FiscalReceiptStatus.Signed or Fiscal.FiscalReceiptStatus.SignedLate
            && await db.FiscalOutages.AsNoTracking().AnyAsync(o => o.EndedByTransactionId == transactionId, cancellationToken))
        {
            return new ClosingNullReceipt(transactionId, "ended");
        }

        return new ClosingNullReceipt(transactionId, status == Fiscal.FiscalReceiptStatus.DeviceFailed ? "failed" : "pending");
    }

    private static async Task<IResult> ReopenDay(
        Guid id,
        Guid closingId,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            if (await RegisterLedger.LockAsync(db, id, cancellationToken) is not { } locked)
            {
                return new CloseOutcome(Preconditions.NotFound(), null, false, null);
            }

            var closing = await db.RegisterDayClosings.FirstOrDefaultAsync(c => c.Id == closingId && c.RegisterId == id, cancellationToken);
            if (closing is null)
            {
                return new CloseOutcome(Preconditions.NotFound(), null, false, null);
            }

            if (await db.CardPayments.AnyAsync(p => p.RegisterId == id && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), cancellationToken))
            {
                return new CloseOutcome(PosRefusal.Of(PosRefusal.CardPaymentRunning), null, false, null);
            }

            var now = time.GetUtcNow();
            var day = await db.RegisterDays.SingleAsync(d => d.Id == closing.DayId, cancellationToken);
            var latest = await db.RegisterDayClosings.AsNoTracking().Where(c => c.DayId == day.Id)
                .OrderByDescending(c => c.ClosedAt).ThenByDescending(c => c.Id).Select(c => c.Id).FirstAsync(cancellationToken);
            if (closing.ReopenedAt is not null
                || latest != closing.Id
                || day.Status != DayStatus.Closed
                || day.Date != clock.Today(now)
                || locked.State.OpenDayId is not null)
            {
                return new CloseOutcome(PosRefusal.Of(PosRefusal.NotReopenable), null, false, null);
            }

            closing.ReopenedAt = now;
            closing.ReopenedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty;
            closing.ReopenedByName = actor.DisplayName;
            day.Status = DayStatus.Open;
            locked.State.OpenDayId = day.Id;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            // A reopened closing is never offered again.
            return new CloseOutcome(null, DayClosingResponse.From(closing, day.Date, false), false, day.Date);
        }, cancellationToken);

        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(logger, id, code);
            }

            return refusal;
        }

        PosLog.DayReopened(logger, id, outcome.Date!.Value);
        return Results.Ok(outcome.Closing);
    }
}
