namespace Kilian.Api.Fiscal;

/// <summary>
/// The fiscal state of a transaction as the register shows it (contract <c>TransactionFiscal</c>): the signing status, the Belegnummer and the Kassen-ID once signed,
/// whether the receipt was printed as an outage receipt (no signature at the time) and when the result was stored.
/// </summary>
public sealed record TransactionFiscal(string Status, string? ReceiptNumber, string? CashBoxIdentification, bool OutageReceipt, DateTimeOffset? SignedAt)
{
    /// <summary>The wire value of a signing status.</summary>
    public static string StatusName(FiscalReceiptStatus status) => status switch
    {
        FiscalReceiptStatus.Signed => "signed",
        FiscalReceiptStatus.SignedLate => "signedLate",
        FiscalReceiptStatus.DeviceFailed => "deviceFailed",
        _ => "pending",
    };

    /// <summary>The state of a stored fiscal receipt.</summary>
    public static TransactionFiscal From(FiscalReceipt receipt) => new(
        StatusName(receipt.Status),
        receipt.ReceiptIdentification,
        receipt.CashBoxIdentification,
        receipt.OutageReceiptAt is not null,
        receipt.SignedAt);
}
