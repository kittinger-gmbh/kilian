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

    /// <summary>Copy of the tax rate's value at finalize.</summary>
    public decimal TaxRate { get; set; }

    public Guid TaxRateId { get; set; }

    /// <summary>The proceeds account of the article's category at finalize.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Percent of the line discount when it was entered or defaulted as a percentage (feature 015).</summary>
    public decimal? LineDiscountPercent { get; set; }

    /// <summary>Where the line discount came from (feature 015). Stored as <c>tinyint</c>.</summary>
    public LineDiscountSource LineDiscountSource { get; set; }

    /// <summary>The eligibility of the article for the customer default, recorded when the line was added (feature 015).</summary>
    public bool CustomerDiscountEligible { get; set; } = true;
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
