namespace Kilian.Api.Receipts;

/// <summary>Which print of a receipt this is. Stored as <c>tinyint</c>.</summary>
public enum ReceiptPrintVariant : byte
{
    Original = 1,
    Copy = 2,
    OutageOriginal = 3,

    /// <summary>Zweitschrift of an outage receipt.</summary>
    OutageDuplicate = 4,
}

/// <summary>The outcome of a receipt print. Stored as <c>tinyint</c>.</summary>
public enum ReceiptPrintOutcome : byte
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    Unknown = 3,

    /// <summary>Waiting for the printer to come back; sent by the print queue or expired after its deadline.</summary>
    Queued = 4,
}

/// <summary>A print of a receipt (table <c>ReceiptPrints</c>); a business record kept 7 years.</summary>
public sealed class ReceiptPrint
{
    public const int PrinterNameMaxLength = 60;
    public const int ReasonMaxLength = 30;

    /// <summary>The client's <c>printId</c> (idempotency) or server-generated for automatic prints.</summary>
    public Guid Id { get; set; }

    public Guid TransactionId { get; set; }

    public ReceiptPrintVariant Variant { get; set; }

    /// <summary>No foreign key: the printer may be deleted later while this record stays.</summary>
    public Guid PrinterId { get; set; }

    /// <summary>Snapshot of the printer's name at printing.</summary>
    public string PrinterName { get; set; } = "";

    /// <summary>The <c>PrintJobs</c> id (that row disappears after 24 h); <c>null</c> while the print is queued and no job exists yet.</summary>
    public Guid? JobId { get; set; }

    /// <summary>The print was triggered by the system (for example after the sale) and not by a user's request.</summary>
    public bool Automatic { get; set; }

    public DateTimeOffset? RequestedAt { get; set; }

    public Guid? RequestedById { get; set; }

    public string? RequestedByName { get; set; }

    public ReceiptPrintOutcome Outcome { get; set; }

    public string? Reason { get; set; }
}
