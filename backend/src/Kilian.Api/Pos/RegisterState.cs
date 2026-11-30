namespace Kilian.Api.Pos;

/// <summary>
/// The cash state of one register (1:1 with <see cref="Registers.Register"/>, primary key <c>RegisterId</c>). Table <c>RegisterStates</c>.
/// Every transaction, closing and reopening locks this row (<c>UPDLOCK, ROWLOCK</c>) before it reads or writes anything (research R3).
/// </summary>
public sealed class RegisterState
{
    /// <summary>The register this state belongs to; the row is deleted with the register.</summary>
    public Guid RegisterId { get; set; }

    /// <summary>Current cash in euros; never below 0,00 (<c>CHECK Balance &gt;= 0</c>); starts at 0,00.</summary>
    public decimal Balance { get; set; }

    /// <summary>Number of the latest transaction; 0 before the first one. Numbers are gap-free (FR-031).</summary>
    public int LastNumber { get; set; }

    /// <summary>Sum of sale and cancellation totals since creation (FR-033).</summary>
    public decimal TurnoverTotal { get; set; }

    /// <summary>The day that is currently open, or <c>null</c> when the register is closed for the day.</summary>
    public Guid? OpenDayId { get; set; }
}
