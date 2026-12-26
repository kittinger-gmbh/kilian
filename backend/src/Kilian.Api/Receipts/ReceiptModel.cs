namespace Kilian.Api.Receipts;

/// <summary>The kind of receipt. Decides the title, whether lines and a tax table are printed, and the payment block.</summary>
public enum ReceiptKind
{
    Sale,
    Cancellation,
    Deposit,
    Withdrawal,
    Start,
    Null,
    Monthly,
    Yearly,
    Stop,

    /// <summary>The unsigned day report ("Tagesbericht", spec FR-029): no receipt, no number, no QR code; the data is <see cref="ReceiptModel.DayReport"/>.</summary>
    DayReport,
}

/// <summary>Which print of the receipt this is: the original, a Belegkopie or the Zweitschrift of an outage receipt.</summary>
public enum ReceiptCopyKind
{
    None,
    Copy,
    Zweitschrift,
}

/// <summary>How a row of the receipt is drawn.</summary>
public enum ReceiptRowStyle
{
    Regular,
    Bold,
    DoubleHeight,
    Band,
    Logo,
    Qr,
}

/// <summary>The company data as printed on the receipt (the <c>CompanyProfileVersions</c> row the fiscal receipt refers to).</summary>
public sealed record ReceiptCompany
{
    public string Name { get; init; } = "";

    public IReadOnlyList<string> AddressLines { get; init; } = [];

    public string? Uid { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? Website { get; init; }

    public string? HeaderText { get; init; }

    public string? FooterText { get; init; }

    /// <summary>Binary PBM (<c>P4</c>), at most 576 x 200, drawn 1:1 at the left edge.</summary>
    public byte[]? LogoPbm { get; init; }
}

/// <summary>A sale or cancellation line.</summary>
public sealed record ReceiptLine
{
    public string Name { get; init; } = "";

    /// <summary>Negative for a return line.</summary>
    public decimal Quantity { get; init; }

    /// <summary>Gross unit price.</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>Line discount in euro with the sign of the line; 0 = none.</summary>
    public decimal Discount { get; init; }

    /// <summary>Tax rate in percent; <c>null</c> for a line on a Verrechnungskonto (feature 017), which is not the same as 0 %.</summary>
    public decimal? TaxRate { get; init; }

    /// <summary>"A" to "E"; "V" for a line on a Verrechnungskonto.</summary>
    public string TaxMarker { get; init; } = "";

    /// <summary>The line total after the line discount.</summary>
    public decimal Total => Quantity * UnitPrice - Discount;

    /// <summary>
    /// The stored line total: after the line discount and the line's share of the transaction discount (<c>RegisterSaleLines.LineTotal</c>),
    /// negative for a return line. The tax table sums it.
    /// </summary>
    public required decimal DiscountedTotal { get; init; }
}

/// <summary>What the fiskaltrust cloud cashbox returned for the receipt.</summary>
public sealed record ReceiptSignature
{
    /// <summary>The RKSV string, printed as a QR code unchanged; null = no QR code.</summary>
    public string? QrData { get; init; }

    /// <summary>E.g. "Sicherheitseinrichtung ausgefallen", printed under the QR code or alone.</summary>
    public string? Caption { get; init; }

    /// <summary>Text signatures (Startbeleg, Monatsbeleg, ...), printed after the QR code.</summary>
    public IReadOnlyList<string> TextLines { get; init; } = [];
}

/// <summary>Everything the renderer needs; a snapshot, so a copy reproduces the original.</summary>
public sealed record ReceiptModel
{
    public ReceiptKind Kind { get; init; }

    public ReceiptCopyKind Copy { get; init; }

    public ReceiptCompany Company { get; init; } = new();

    public string RegisterName { get; init; } = "";

    public string KassenId { get; init; } = "";

    /// <summary>The Belegnummer; null while the receipt is unsigned (outage receipt).</summary>
    public string? ReceiptNumber { get; init; }

    /// <summary>Printed as dd.MM.yyyy and HH:mm:ss of its own offset.</summary>
    public DateTimeOffset Moment { get; init; }

    /// <summary>The receipt number a cancellation refers to.</summary>
    public string? CancelsReceiptNumber { get; init; }

    /// <summary>Deposit and withdrawal.</summary>
    public string? Reason { get; init; }

    public IReadOnlyList<ReceiptLine> Lines { get; init; } = [];

    /// <summary>Positive = discount.</summary>
    public decimal TransactionDiscount { get; init; }

    /// <summary>The sum of the line totals minus the transaction discount; negative = paid out.</summary>
    public decimal Total { get; init; }

    /// <summary>
    /// Cash handed over. Without a card part the change is <c>Given - Total</c> and the cash line reads "Bar gegeben"; with one the cash
    /// part is <see cref="CashPart"/> and the change is <see cref="Change"/>.
    /// </summary>
    public decimal? Given { get; init; }

    /// <summary>The cash part of a sale (positive) or the cash paid out for a cancellation (negative); <c>null</c> = no explicit part (cash only).</summary>
    public decimal? CashPart { get; init; }

    /// <summary>The change returned for <see cref="Given"/> against <see cref="CashPart"/> (feature 013 <c>Change</c>).</summary>
    public decimal? Change { get; init; }

    /// <summary>The card part (feature 013): positive for a sale, negative for the refund of a cancellation; <c>null</c> = no card part.</summary>
    public decimal? CardAmount { get; init; }

    /// <summary>SumUp's transaction code of the card payment (of the original payment for a cancellation).</summary>
    public string? CardCode { get; init; }

    /// <summary>The card brand as SumUp reports it (<c>VISA</c>, <c>MASTERCARD</c> ...); <c>null</c> = unknown.</summary>
    public string? CardBrand { get; init; }

    /// <summary>The last four digits of the card, digits only; <c>null</c> = unknown. Never more of the card number is stored or printed.</summary>
    public string? CardLast4 { get; init; }

    /// <summary>A cancellation with a card part: the card part is printed as a refund ("Karte (Erstattung)").</summary>
    public bool IsRefund { get; init; }

    public ReceiptSignature? Signature { get; init; }

    /// <summary>The data of a <see cref="ReceiptKind.DayReport"/>; <c>null</c> for every other kind.</summary>
    public DayReportData? DayReport { get; init; }
}

/// <summary>One tax rate of the day report: the rate in percent and the gross turnover of the day at that rate.</summary>
public sealed record DayReportTax(decimal Rate, decimal Gross);

/// <summary>One counted denomination of the day report (euro value and count).</summary>
public sealed record DayReportDenomination(decimal Value, int Count);

/// <summary>
/// What the day report prints (spec FR-029, research R25): the figures of the closing's stored snapshot, the closing's time and the name stored with it, and the counted
/// denominations when the day was counted "Nach Stückelung". <see cref="Deposits"/> and <see cref="Withdrawals"/> are signed effects on the cash, as in the day figures.
/// </summary>
public sealed record DayReportData
{
    public DateOnly Date { get; init; }

    /// <summary>The time of closing, in shop time ("Abgeschlossen HH:mm von ...").</summary>
    public DateTimeOffset ClosedAt { get; init; }

    public string ClosedBy { get; init; } = "";

    public decimal OpeningBalance { get; init; }

    public int SalesCount { get; init; }

    public decimal GrossTurnover { get; init; }

    /// <summary>The amounts on a Verrechnungskonto (feature 017, research R6); <c>null</c> on a day without such lines.</summary>
    public decimal? ClearingTotal { get; init; }

    public decimal CashTurnover { get; init; }

    public decimal CardTurnover { get; init; }

    public decimal ReturnsTotal { get; init; }

    public int CancellationsCount { get; init; }

    public decimal CancellationsTotal { get; init; }

    public decimal DiscountsTotal { get; init; }

    public int DepositsCount { get; init; }

    public decimal Deposits { get; init; }

    public int WithdrawalsCount { get; init; }

    public decimal Withdrawals { get; init; }

    public IReadOnlyList<DayReportTax> TaxTotals { get; init; } = [];

    public decimal Expected { get; init; }

    public decimal Counted { get; init; }

    /// <summary>The counted denominations with non-zero counts, largest value first; <c>null</c> when only the total was counted.</summary>
    public IReadOnlyList<DayReportDenomination>? Denominations { get; init; }
}

/// <summary>A row of the tax table. The row of the Verrechnungskonto amounts (feature 017) has a gross amount only.</summary>
public sealed record ReceiptTaxRow(string Marker, decimal? Rate, decimal? Net, decimal? Tax, decimal Gross);

/// <summary>A row of the receipt. <paramref name="Top"/> and <paramref name="Height"/> are pixels of the image.</summary>
public sealed record ReceiptRow(string Text, ReceiptRowStyle Style, int Top, int Height);

/// <summary>What <see cref="ReceiptRenderer.Render"/> draws: the rows in order and the tax table.</summary>
public sealed record ReceiptDocument(IReadOnlyList<ReceiptRow> Rows, IReadOnlyList<ReceiptTaxRow> TaxTable);
