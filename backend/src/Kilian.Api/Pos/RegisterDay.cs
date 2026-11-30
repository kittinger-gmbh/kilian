namespace Kilian.Api.Pos;

/// <summary>Status of a business day of one register. Stored as <c>tinyint</c>.</summary>
public enum DayStatus : byte
{
    /// <summary>Transactions may be recorded.</summary>
    Open = 1,

    /// <summary>Closed by a closing; reopened only as the register's latest day, today (see <see cref="RegisterDayClosing"/>).</summary>
    Closed = 2,
}

/// <summary>
/// A business day of one register, keyed by the calendar date in the shop time zone (research R5). Table <c>RegisterDays</c>.
/// A day row is created by the first transaction of that date.
/// </summary>
public sealed class RegisterDay
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid RegisterId { get; set; }

    /// <summary>The calendar date in the shop time zone; unique per register.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Time of the first transaction of the day.</summary>
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>The balance before the first transaction of the day.</summary>
    public decimal OpeningBalance { get; set; }

    public DayStatus Status { get; set; } = DayStatus.Open;
}
