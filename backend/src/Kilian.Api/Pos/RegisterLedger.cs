using System.Globalization;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The register and its cash state as locked by <see cref="RegisterLedger.LockAsync"/>.</summary>
internal sealed record LockedRegister(Register Register, RegisterState State);

/// <summary>The business day a transaction is recorded on, or the refusal the day rules gave.</summary>
internal sealed record DayOutcome(RegisterDay? Day, DomainRefusal? Refusal);

/// <summary>The numbers one transaction takes from the register, or the refusal (<c>insufficientCash</c>).</summary>
internal sealed record Booking(int Number, decimal BalanceAfter, decimal TurnoverAfter, DomainRefusal? Refusal);

/// <summary>
/// The cash ledger of one register (research R3, R5): locks the register and its state, applies the day rules, and hands out the next
/// number with the new balance and turnover. All of it runs inside the caller's transaction (inside the execution strategy), so the
/// numbers are gap-free, the balance never goes below 0,00 and nothing is kept when the caller refuses or rolls back. The caller keeps the
/// lock order register, state, articles, locations (<see cref="RowLocks"/>): articles and locations are locked after <see cref="BeginDayAsync"/>.
/// </summary>
internal static class RegisterLedger
{
    /// <summary>
    /// Locks the register row, then its state row (both <c>UPDLOCK, ROWLOCK</c>). <c>null</c> when the register (or its state) does not exist.
    /// </summary>
    public static async Task<LockedRegister?> LockAsync(KilianDbContext db, Guid registerId, CancellationToken cancellationToken)
    {
        var register = await db.LockRegisterAsync(registerId, cancellationToken);
        if (register is null)
        {
            return null;
        }

        var state = await db.LockStateAsync(registerId, cancellationToken);
        return state is null ? null : new LockedRegister(register, state);
    }

    /// <summary>
    /// Applies the day rules (<see cref="DayRules"/>, research R5) for a transaction at <paramref name="now"/>: an earlier day still open is
    /// <c>dayNotClosed</c> (with its date), today's day closed is <c>dayClosed</c>, otherwise today's day is used or created (opening
    /// balance = current balance) and becomes the open day. The new day is only added to the context; the caller saves it with the transaction.
    /// </summary>
    public static async Task<DayOutcome> BeginDayAsync(
        KilianDbContext db,
        RegisterState state,
        DateTimeOffset now,
        ShopClock clock,
        CancellationToken cancellationToken)
    {
        var (decision, todayDay, today) = await DecideAsync(db, state, now, clock, cancellationToken);
        switch (decision.Action)
        {
            case DayAction.Refuse:
                return new DayOutcome(null, Refusal(decision));
            case DayAction.CreateDay:
                var created = new RegisterDay { RegisterId = state.RegisterId, Date = today, OpenedAt = now, OpeningBalance = state.Balance };
                db.RegisterDays.Add(created);
                state.OpenDayId = created.Id;
                return new DayOutcome(created, null);
            default:
                state.OpenDayId = todayDay!.Id;
                return new DayOutcome(todayDay, null);
        }
    }

    /// <summary>
    /// The read-only half of <see cref="BeginDayAsync"/>: the same day rules, but no day is created and the state is not touched. The
    /// outcome carries the id of the day the transaction would use, or <c>null</c> when it would begin today's day (a card payment start,
    /// feature 013: it must not leave a day behind when SumUp refuses).
    /// </summary>
    public static async Task<(Guid? DayId, DomainRefusal? Refusal)> PeekDayAsync(
        KilianDbContext db,
        RegisterState state,
        DateTimeOffset now,
        ShopClock clock,
        CancellationToken cancellationToken)
    {
        var (decision, todayDay, _) = await DecideAsync(db, state, now, clock, cancellationToken);
        return decision.Action == DayAction.Refuse ? (null, Refusal(decision)) : (todayDay?.Id, null);
    }

    private static async Task<(DayDecision Decision, RegisterDay? TodayDay, DateOnly Today)> DecideAsync(
        KilianDbContext db,
        RegisterState state,
        DateTimeOffset now,
        ShopClock clock,
        CancellationToken cancellationToken)
    {
        DateOnly? openDate = null;
        if (state.OpenDayId is { } openId)
        {
            openDate = await db.RegisterDays.AsNoTracking().Where(d => d.Id == openId).Select(d => (DateOnly?)d.Date).FirstOrDefaultAsync(cancellationToken);
        }

        var today = clock.Today(now);
        var todayDay = await db.RegisterDays.Where(d => d.RegisterId == state.RegisterId && d.Date == today).FirstOrDefaultAsync(cancellationToken);
        return (DayRules.Decide(new DayState(openDate, todayDay?.Status), today), todayDay, today);
    }

    private static DomainRefusal Refusal(DayDecision decision) =>
        decision.Refusal == DayRefusal.DayNotClosed
            ? PosRefusal.Refuse(
                PosRefusal.DayNotClosed,
                new Dictionary<string, object?> { ["date"] = decision.Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })
            : PosRefusal.Refuse(PosRefusal.DayClosed);

    /// <summary>
    /// Takes the next number for a special receipt (feature 012): <c>LastNumber + 1</c> with the balance and turnover unchanged; no business day is
    /// opened or used (<c>OpenDayId</c> is not touched).
    /// </summary>
    public static Booking BookSpecial(RegisterState state)
    {
        state.LastNumber++;
        return new Booking(state.LastNumber, state.Balance, state.TurnoverTotal, null);
    }

    /// <summary>
    /// Takes the next number: <c>LastNumber + 1</c>, balance plus <paramref name="cashEffect"/> (<c>insufficientCash</c> with the current balance
    /// when that would be below 0,00), turnover plus <paramref name="turnoverDelta"/>. The state row is updated in the context.
    /// </summary>
    public static Booking Book(RegisterState state, decimal cashEffect, decimal turnoverDelta)
    {
        if (state.Balance + cashEffect < 0m)
        {
            return new Booking(0, 0m, 0m, PosRefusal.Refuse(
                PosRefusal.InsufficientCash,
                new Dictionary<string, object?> { ["available"] = state.Balance }));
        }

        state.Balance += cashEffect;
        state.TurnoverTotal += turnoverDelta;
        state.LastNumber++;
        return new Booking(state.LastNumber, state.Balance, state.TurnoverTotal, null);
    }
}
