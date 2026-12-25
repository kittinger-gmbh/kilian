namespace Kilian.Api.Registers;

/// <summary>
/// A cash register (Kasse): master data of a point of sale. Table <c>Registers</c>. The cash state (balance, numbers, the open day) lives
/// in <see cref="Pos.RegisterState"/> so that sales do not change the row the Admin's ETag is taken from (research R3).
/// </summary>
public sealed class Register
{
    public const int NameMaxLength = 100;

    public const int CashBoxIdentificationMaxLength = 50;

    /// <summary>The register identifier; never reused (FR-006).</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Trimmed, 1 to 100 characters; unique ignoring case (computed <c>NameKey</c> in the database).</summary>
    public string Name { get; set; } = "";

    /// <summary>The stock location the register sells from; active when set or changed.</summary>
    public Guid LocationId { get; set; }

    /// <summary>The asset account (2000 to 2999) the cash is booked on; changeable only while no transaction exists.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The card terminal of the register (feature 013); many registers may share one; only an active terminal can be set.</summary>
    public Guid? CardTerminalId { get; set; }
    /// <summary>The register's receipt printer ("Bondrucker", type <c>Receipt</c>); several registers may share one.</summary>
    public Guid? ReceiptPrinterId { get; set; }

    /// <summary>fiskaltrust <c>ftQueueID</c>; unique when set; changeable only while no start receipt exists.</summary>
    public Guid? FiscalQueueId { get; set; }

    /// <summary>The Kassen-ID from the connection check; underscore, slash and backslash are not allowed.</summary>
    public string? CashBoxIdentification { get; set; }

    /// <summary>Step 2 "Kassa in FinanzOnline registriert".</summary>
    public DateTimeOffset? FonRegisteredAt { get; set; }

    public Guid? FonRegisteredById { get; set; }

    public string? FonRegisteredByName { get; set; }

    /// <summary>Step 4, only after the stop receipt.</summary>
    public DateTimeOffset? FonDeregisteredAt { get; set; }

    public Guid? FonDeregisteredById { get; set; }

    public string? FonDeregisteredByName { get; set; }

    /// <summary>An inactive register leaves the selection list; deactivation needs no open day.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
