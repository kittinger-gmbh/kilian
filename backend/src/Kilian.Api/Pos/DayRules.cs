using Kilian.Api.Hosting;

namespace Kilian.Api.Pos;

/// <summary>What a new transaction does with the business day (research R5).</summary>
public enum DayAction
{
    /// <summary>Record into today's open day.</summary>
    UseDay,

    /// <summary>Create today's day (first transaction of the date), opening balance = current balance.</summary>
    CreateDay,

    /// <summary>The transaction is refused; see <see cref="DayDecision.Refusal"/>.</summary>
    Refuse,
}

/// <summary>Why a transaction is refused by the day rules (<c>PosRefusal</c> codes <c>dayNotClosed</c> and <c>dayClosed</c>).</summary>
public enum DayRefusal
{
    /// <summary>An earlier day is still open; <see cref="DayDecision.Date"/> names it.</summary>
    DayNotClosed,

    /// <summary>Today's day is already closed.</summary>
    DayClosed,
}

/// <summary>The result of <see cref="DayRules.Decide(DayState, DateOnly)"/>.</summary>
public sealed record DayDecision(DayAction Action, DayRefusal? Refusal = null, DateOnly? Date = null);

/// <summary>
/// The register's day state as read under the state lock: the date of the open day (<c>null</c> when none is open) and the status of
/// today's day row (<c>null</c> when there is none).
/// </summary>
public sealed record DayState(DateOnly? OpenDayDate, DayStatus? TodayStatus);

/// <summary>
/// Pure day rules of the register (research R5, FR-028, FR-043). The caller reads the <see cref="DayState"/> under the register state lock
/// and applies the decision; the date comes from the given instant in the shop time zone, never from a device clock.
/// </summary>
public static class DayRules
{
    /// <summary>
    /// Decides a transaction at <paramref name="today"/>: an open day from an earlier date refuses (<c>dayNotClosed</c>); today's day being
    /// closed refuses (<c>dayClosed</c>); otherwise today's day is used or, when missing, created.
    /// </summary>
    public static DayDecision Decide(DayState state, DateOnly today)
    {
        if (state.OpenDayDate is { } openDate && openDate < today)
        {
            return new DayDecision(DayAction.Refuse, DayRefusal.DayNotClosed, openDate);
        }

        if (state.TodayStatus == DayStatus.Closed)
        {
            return new DayDecision(DayAction.Refuse, DayRefusal.DayClosed, today);
        }

        return state.TodayStatus is null
            ? new DayDecision(DayAction.CreateDay)
            : new DayDecision(DayAction.UseDay);
    }

    /// <summary>The same decision with "today" derived from <paramref name="now"/> in the shop time zone (<see cref="ShopClock"/>).</summary>
    public static DayDecision Decide(DayState state, DateTimeOffset now, ShopClock clock) => Decide(state, clock.Today(now));

    /// <summary>
    /// The day a closing refers to: the open day, whatever its date (closing an earlier unclosed day is allowed, research R5);
    /// <c>null</c> when no day is open (<c>noOpenDay</c>).
    /// </summary>
    public static DateOnly? ClosingDay(DayState state) => state.OpenDayDate;
}
