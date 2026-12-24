namespace Kilian.Api.Fiscal;

/// <summary>The fiscal status of a register (data-model.md, <c>RegisterFiscalStates.Status</c>). Stored as <c>tinyint</c>.</summary>
public enum RegisterFiscalStatus : byte
{
    /// <summary>Not yet connected to a fiscal queue.</summary>
    NotFiscalized = 0,

    /// <summary>Connected; the start receipt is missing.</summary>
    Connected = 1,

    /// <summary>The start receipt is signed.</summary>
    InOperation = 2,

    /// <summary>The stop receipt is signed (irreversible).</summary>
    Stopped = 3,
}

/// <summary>
/// The runtime fiscal state of a register (1:1 with <c>Registers</c>, table <c>RegisterFiscalStates</c>), kept apart from master data so that
/// signing never changes the register's ETag. Locked after <c>RegisterStates</c>.
/// </summary>
public sealed class RegisterFiscalState
{
    public Guid RegisterId { get; set; }

    public RegisterFiscalStatus Status { get; set; }

    /// <summary>The open outage, if any (at most one per register).</summary>
    public Guid? OpenOutageId { get; set; }

    /// <summary>First day of the month of the last monthly or yearly receipt.</summary>
    public DateOnly? LastPeriodReceiptMonth { get; set; }

    /// <summary><c>ftState</c> of the latest response (diagnostics).</summary>
    public long? LastState { get; set; }

    /// <summary>From the start receipt's QR data.</summary>
    public string? CertificateSerial { get; set; }

    /// <summary>Number of <c>FiscalReceipts</c> rows that are pending, maintained in the same transactions.</summary>
    public int PendingCount { get; set; }
}
