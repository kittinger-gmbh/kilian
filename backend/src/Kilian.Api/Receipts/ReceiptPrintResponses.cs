using Kilian.Api.Fiscal;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Receipts;

/// <summary>The outcome of one print as the register shows it (contract <c>PrintOutcome</c>): <c>queued</c> and <c>pending</c> are not final.</summary>
public sealed record PrintOutcomeResponse(string Outcome, string? Reason)
{
    /// <summary>The wire value of an outcome.</summary>
    public static string OutcomeName(ReceiptPrintOutcome outcome) => outcome switch
    {
        ReceiptPrintOutcome.Queued => "queued",
        ReceiptPrintOutcome.Sent => "sent",
        ReceiptPrintOutcome.Failed => "failed",
        ReceiptPrintOutcome.Unknown => "unknown",
        _ => "pending",
    };

    /// <summary>The outcome of a stored print row.</summary>
    public static PrintOutcomeResponse From(ReceiptPrint print) => new(OutcomeName(print.Outcome), print.Reason);
}

/// <summary>The automatic print of a just-recorded transaction (contract <c>ReceiptPrintRef</c>, research R23): the id to follow with <c>getReceiptPrint</c> and its outcome now.</summary>
public sealed record ReceiptPrintRef(Guid Id, string Outcome)
{
    public static ReceiptPrintRef From(ReceiptPrint print) => new(print.Id, PrintOutcomeResponse.OutcomeName(print.Outcome));
}

/// <summary>
/// The state of one receipt print (contract <c>ReceiptPrintResult</c>): the outcome and reason of the print, which variant it is, the outcome of the Zweitschrift of an
/// outage receipt and the fiscal state of the transaction. <see cref="PrinterStatus"/> is the effective status of the receipt printer (feature 011) when the print failed with
/// <c>printerUnavailable</c> in the request that answers it (<c>printReceipt</c>), so the register can say "Bondrucker … ist {Status}"; otherwise <c>null</c>.
/// </summary>
public sealed record ReceiptPrintStateResponse(
    string Outcome,
    string? Reason,
    string Variant,
    PrintOutcomeResponse? DuplicateOutcome,
    TransactionFiscal Fiscal,
    string? PrinterStatus = null)
{
    /// <summary>
    /// The state of a stored print, or <c>null</c> when its transaction has no fiscal receipt. The Zweitschrift of an outage original is looked up as its <c>duplicateOutcome</c>.
    /// </summary>
    public static async Task<ReceiptPrintStateResponse?> LoadAsync(Data.KilianDbContext db, ReceiptPrint print, string? printerStatus, CancellationToken cancellationToken)
    {
        var fiscal = await db.FiscalReceipts.AsNoTracking().FirstOrDefaultAsync(f => f.TransactionId == print.TransactionId, cancellationToken);
        if (fiscal is null)
        {
            return null;
        }

        PrintOutcomeResponse? duplicate = null;
        if (print.Variant == ReceiptPrintVariant.OutageOriginal)
        {
            var second = await db.ReceiptPrints.AsNoTracking()
                .Where(p => p.TransactionId == print.TransactionId && p.Variant == ReceiptPrintVariant.OutageDuplicate && p.RequestedAt >= print.RequestedAt)
                .OrderBy(p => p.RequestedAt).ThenBy(p => p.Id).FirstOrDefaultAsync(cancellationToken);
            duplicate = second is null ? null : PrintOutcomeResponse.From(second);
        }

        return new ReceiptPrintStateResponse(
            PrintOutcomeResponse.OutcomeName(print.Outcome),
            print.Reason,
            VariantName(print.Variant),
            duplicate,
            TransactionFiscal.From(fiscal),
            print.Reason == "printerUnavailable" ? printerStatus : null);
    }

    /// <summary>The wire value of a variant: <c>original</c>, <c>copy</c>, <c>outageOriginal</c> (also for the Zweitschrift row, which is reported as the original's <c>duplicateOutcome</c>).</summary>
    public static string VariantName(ReceiptPrintVariant variant) => variant switch
    {
        ReceiptPrintVariant.Copy => "copy",
        ReceiptPrintVariant.OutageOriginal or ReceiptPrintVariant.OutageDuplicate => "outageOriginal",
        _ => "original",
    };
}
