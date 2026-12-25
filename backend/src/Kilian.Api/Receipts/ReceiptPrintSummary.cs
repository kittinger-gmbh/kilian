namespace Kilian.Api.Receipts;

/// <summary>
/// The print status of a transaction as the register shows it (contract <c>ReceiptPrintSummary</c>, spec FR-023, FR-038; data-model "Print status"): <c>printed</c> when an original
/// (or outage original) was sent, <c>unknown</c> when the best an original reached was an unknown outcome, <c>failed</c> when an original failed and none succeeded,
/// <c>notPrinted</c> when there is no original yet or one is still queued or pending. <see cref="Copies"/> counts the copies that were sent or have an unknown outcome; the Zweitschrift
/// of an outage receipt is part of the outage original and is not a copy.
/// </summary>
public sealed record ReceiptPrintSummary(string Status, int Copies, DateTimeOffset? LastAttemptAt)
{
    public const string NotPrinted = "notPrinted";
    public const string Printed = "printed";
    public const string Failed = "failed";
    public const string Unknown = "unknown";

    /// <summary>Whether the variant is an original of the receipt (the print the customer takes): the original or the outage original.</summary>
    public static bool IsOriginal(ReceiptPrintVariant variant) => variant is ReceiptPrintVariant.Original or ReceiptPrintVariant.OutageOriginal;

    /// <summary>The summary of the prints of one transaction.</summary>
    public static ReceiptPrintSummary From(IReadOnlyCollection<ReceiptPrint> prints)
    {
        var originals = prints.Where(p => IsOriginal(p.Variant)).ToList();
        var status = originals.Any(p => p.Outcome == ReceiptPrintOutcome.Sent)
            ? Printed
            : originals.Any(p => p.Outcome == ReceiptPrintOutcome.Unknown)
                ? Unknown
                : originals.Any(p => p.Outcome is ReceiptPrintOutcome.Queued or ReceiptPrintOutcome.Pending)
                    ? NotPrinted
                    : originals.Count > 0 ? Failed : NotPrinted;
        var copies = prints.Count(p => p.Variant == ReceiptPrintVariant.Copy && p.Outcome is ReceiptPrintOutcome.Sent or ReceiptPrintOutcome.Unknown);
        // A transaction without a print (a deposit or withdrawal, a sale of an unfiscalized register) has no last attempt.
        return new ReceiptPrintSummary(status, copies, prints.Select(p => (DateTimeOffset?)p.RequestedAt).Max());
    }
}
