using System.Globalization;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>Request of <c>closeDay</c> (contract <c>DayClosingInput</c>); nullable so that a missing value reaches the validation as <c>required</c>.</summary>
public sealed record DayClosingInput(decimal? Counted, int? ExpectedLastNumber);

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
    bool CanReopen)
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

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var amount = counted!.Value;
        var last = (int)expectedLastNumber!.Value;
        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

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
            };
            db.RegisterDayClosings.Add(closing);
            day.Status = DayStatus.Closed;
            state.OpenDayId = null;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            // The new closing is the latest one (the state lock orders closings), the register has no open day now.
            return new CloseOutcome(null, DayClosingResponse.From(closing, day.Date, day.Date == clock.Today(now)), false, day.Date);
        });

        if (outcome.CurrentOverview)
        {
            var overview = await OverviewEndpoints.BuildAsync(db, id, null, 1, clock, time, cancellationToken);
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

        PosLog.DayClosed(logger, id, outcome.Date!.Value);
        return Results.Created($"/api/pos/registers/{id}/closings/{outcome.Closing!.Id}", outcome.Closing);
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
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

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
        });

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
