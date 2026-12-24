namespace Kilian.Api.Pos;

/// <summary>
/// One closing of a business day (Tagesabschluss). Table <c>RegisterDayClosings</c>. Immutable except for the reopen stamp; the figures
/// are a snapshot taken at closing (FR-036). A day can have several closings when it was reopened.
/// </summary>
public sealed class RegisterDayClosing
{
    public const int DenominationsMaxLength = 1000;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid DayId { get; set; }

    public Guid RegisterId { get; set; }

    /// <summary>The counted cash; equals <see cref="Expected"/> (FR-040).</summary>
    public decimal Counted { get; set; }

    /// <summary>The balance at closing.</summary>
    public decimal Expected { get; set; }

    /// <summary>The number of the latest transaction included in the closing.</summary>
    public int LastNumber { get; set; }

    /// <summary>JSON snapshot of the day figures (<c>nvarchar(max)</c>).</summary>
    public string Figures { get; set; } = "";

    /// <summary>JSON of the counted denominations (<c>nvarchar(1000)</c>); <c>null</c> when only the total was entered.</summary>
    public string? Denominations { get; set; }

    public DateTimeOffset ClosedAt { get; set; }

    public Guid ClosedById { get; set; }

    public string ClosedByName { get; set; } = "";

    /// <summary>Set by "Tag wieder öffnen"; <c>null</c> while the closing stands.</summary>
    public DateTimeOffset? ReopenedAt { get; set; }

    public Guid? ReopenedById { get; set; }

    public string? ReopenedByName { get; set; }
}
