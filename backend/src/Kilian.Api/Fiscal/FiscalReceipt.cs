namespace Kilian.Api.Fiscal;

/// <summary>The signing status of a receipt. Stored as <c>tinyint</c>.</summary>
public enum FiscalReceiptStatus : byte
{
    Pending = 0,
    Signed = 1,
    SignedLate = 2,
    DeviceFailed = 3,
}

/// <summary>
/// The fiscal data of one <c>RegisterTransactions</c> row (table <c>FiscalReceipts</c>, PK <see cref="TransactionId"/>). A pending row gets
/// one final status by a conditional update; after that only the <c>Checked</c> stamp can change.
/// </summary>
public sealed class FiscalReceipt
{
    public const int IdentificationMaxLength = 50;

    public Guid TransactionId { get; set; }

    /// <summary>Copy of the transaction's register, for the queue index.</summary>
    public Guid RegisterId { get; set; }

    /// <summary>The register's <c>FiscalQueueId</c> at recording.</summary>
    public Guid QueueId { get; set; }

    /// <summary>Copy of the transaction number (order).</summary>
    public int Number { get; set; }

    /// <summary>The v2 receipt case of the original request.</summary>
    public long ReceiptCase { get; set; }

    /// <summary>Snapshot of the register name for the receipt.</summary>
    public string RegisterName { get; set; } = "";

    /// <summary>Snapshot of the company profile for the receipt.</summary>
    public Guid CompanyProfileVersionId { get; set; }

    public FiscalReceiptStatus Status { get; set; }

    /// <summary>Set when printed as an outage receipt; switches the row to late mode.</summary>
    public DateTimeOffset? OutageReceiptAt { get; set; }

    public Guid? OutageId { get; set; }

    /// <summary><c>ftReceiptIdentification</c> (Belegnummer), set with the result.</summary>
    public string? ReceiptIdentification { get; set; }

    public string? CashBoxIdentification { get; set; }

    /// <summary>The RKSV machine-readable code (QR item data).</summary>
    public string? QrData { get; set; }

    public string? SignatureCaption { get; set; }

    /// <summary>JSON array of the other signature items to print.</summary>
    public string? TextSignatures { get; set; }

    /// <summary><c>ftState</c>.</summary>
    public long? State { get; set; }

    /// <summary>KILIAN time the result was stored.</summary>
    public DateTimeOffset? SignedAt { get; set; }

    /// <summary><c>ftReceiptMoment</c>.</summary>
    public DateTimeOffset? ResponseMoment { get; set; }

    /// <summary>The BMF app check stamp, only for the kinds Start and Yearly.</summary>
    public DateTimeOffset? CheckedAt { get; set; }

    public Guid? CheckedById { get; set; }

    public string? CheckedByName { get; set; }
}
