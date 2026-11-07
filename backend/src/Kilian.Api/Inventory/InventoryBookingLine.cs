namespace Kilian.Api.Inventory;

/// <summary>
/// The frozen evaluation of a booked run for one article (research R9), one row per evaluated article, also without a difference.
/// Table <c>InventoryBookingLines</c>. Snapshots: the article may be changed or deleted later without changing these rows.
/// </summary>
public sealed class InventoryBookingLine
{
    public const int ArticleNameMaxLength = 200;
    public const int ManufacturerNumberMaxLength = 50;
    public const int VendorNameMaxLength = 100;

    public Guid RunId { get; set; }

    /// <summary>Part of the key; deliberately without a foreign key to the article.</summary>
    public Guid ArticleId { get; set; }

    public string ArticleName { get; set; } = "";

    public string? ManufacturerNumber { get; set; }

    public string VendorName { get; set; } = "";

    /// <summary>Snapshot of the vendor's id, for the vendor filter and options of the booked evaluation; deliberately without a foreign key.</summary>
    public Guid? VendorId { get; set; }

    /// <summary>The vendor's calculation factor at booking.</summary>
    public decimal CalculationFactor { get; set; }

    /// <summary>The unit value used: the valuation if set, else the buying price.</summary>
    public decimal UnitValue { get; set; }

    public ValueBasis ValueBasis { get; set; }

    /// <summary>"Bestand alt": the stock at the Stichzeitpunkt before the booking.</summary>
    public decimal StockBefore { get; set; }

    /// <summary>"Gezählt" and "Bestand neu".</summary>
    public decimal Counted { get; set; }

    /// <summary>The sum of quantity times valuation of the article's entries.</summary>
    public decimal CountedValue { get; set; }

    /// <summary><see cref="Counted"/> minus <see cref="StockBefore"/>; a ledger row exists exactly when it is not 0.</summary>
    public decimal Change { get; set; }
}

/// <summary>Which value was used for an article in a booked run. Stored as <c>tinyint</c>; append only, never renumber.</summary>
public enum ValueBasis : byte
{
    /// <summary>The article's valuation ("Bewertung").</summary>
    Valuation = 1,

    /// <summary>The article's buying price ("EK netto").</summary>
    BuyingPrice = 2,
}
