namespace Kilian.Api.Pos;

/// <summary>
/// One line of a sale or cancellation (basket order by <see cref="Position"/>). Table <c>RegisterSaleLines</c>. The article name, EAN, tax
/// rate and account are copied at finalize so the record does not change when the article changes (FR-034).
/// </summary>
public sealed class RegisterSaleLine
{
    public Guid TransactionId { get; set; }

    /// <summary>Basket order, starting at 0.</summary>
    public short Position { get; set; }

    public Guid ArticleId { get; set; }

    public string ArticleName { get; set; } = "";

    /// <summary>The scanned EAN, when the line was added by a scan.</summary>
    public string? Ean { get; set; }

    /// <summary>Sold count (positive) or returned count (negative); one decimal, never 0.</summary>
    public decimal Count { get; set; }

    /// <summary>The unit price as shown when the line was added; above 0,00.</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>The line discount in euros, kept positive; the sign follows <see cref="Count"/> when applied.</summary>
    public decimal LineDiscount { get; set; }

    /// <summary>The share of the transaction discount this line received (FR-021).</summary>
    public decimal DistributedDiscount { get; set; }

    /// <summary>Line amount minus the line discount minus the distributed discount, sign-aware.</summary>
    public decimal LineTotal { get; set; }

    /// <summary>Copy of the tax rate's value at finalize. <c>null</c> exactly when <see cref="TaxRateId"/> is (database <c>CHECK</c>).</summary>
    public decimal? TaxRate { get; set; }

    /// <summary><c>null</c> for a line on a Verrechnungskonto (feature 017, research R5), which is not the same as a rate of 0 %.</summary>
    public Guid? TaxRateId { get; set; }

    /// <summary>The account of the article's category at finalize: a proceeds account, or a Verrechnungskonto (feature 017).</summary>
    public Guid AccountId { get; set; }

    /// <summary>Percent of the line discount when it was entered or defaulted as a percentage (feature 015).</summary>
    public decimal? LineDiscountPercent { get; set; }

    /// <summary>Where the line discount came from (feature 015). Stored as <c>tinyint</c>.</summary>
    public LineDiscountSource LineDiscountSource { get; set; }

    /// <summary>The eligibility of the article for the customer default, recorded when the line was added (feature 015).</summary>
    public bool CustomerDiscountEligible { get; set; } = true;

    /// <summary>
    /// The tax rate of a line, for the code that cannot handle a line without one yet (receipt, signature). The receipt layout and the
    /// signature of lines on a Verrechnungskonto come in phase 10 of feature 017; until then this fails loudly rather than guess a rate
    /// (see also <see cref="Fiscal.FiscalGate.CannotSignWithoutTaxRate"/>).
    /// </summary>
    public (Guid Id, decimal Percentage) RequireTaxRate() =>
        TaxRateId is { } id && TaxRate is { } percentage
            ? (id, percentage)
            : throw new InvalidOperationException($"Line {Position} of transaction {TransactionId} has no tax rate.");
}

/// <summary>Where a line discount came from. Stored as <c>tinyint</c>; append only.</summary>
public enum LineDiscountSource : byte
{
    /// <summary>No line discount.</summary>
    None = 0,

    /// <summary>Entered by the cashier (a euro amount or a percentage), or an explicit removal.</summary>
    Entered = 1,

    /// <summary>The linked customer's discount level.</summary>
    CustomerDefault = 2,
}
