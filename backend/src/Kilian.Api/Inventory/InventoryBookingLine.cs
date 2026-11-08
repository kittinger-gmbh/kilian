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

    /// <summary>20 EANs of 13 digits and 19 separators.</summary>
    public const int EansMaxLength = 279;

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

    /// <summary>Snapshot of the article's EANs at booking: up to 20 EANs of 8 or 13 digits, main EAN first, then in the order added, joined by commas; empty when there are none.</summary>
    public string Eans { get; set; } = "";

    /// <summary>Snapshot of the valuation groups at booking: one per distinct (unit value, adjusted); empty when nothing was counted. Sum of <c>Counted</c> equals <see cref="Counted"/>.</summary>
    public List<InventoryBookingLineValuation> Valuations { get; set; } = [];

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

/// <summary>
/// One valuation group of a frozen booking line (feature 007): the quantity and value counted at one unit value. Table
/// <c>InventoryBookingLineValuations</c>, key <c>(RunId, ArticleId, Position)</c>.
/// </summary>
public sealed class InventoryBookingLineValuation
{
    public Guid RunId { get; set; }

    public Guid ArticleId { get; set; }

    /// <summary>The group's index in the documented order (not adjusted first, then adjusted, each by unit value descending); part of the key.</summary>
    public int Position { get; set; }

    public decimal UnitValue { get; set; }

    /// <summary>Whether the entries took an adjusted ("angepasst") valuation rather than the article's default.</summary>
    public bool IsAdjusted { get; set; }

    public decimal Counted { get; set; }

    public decimal CountedValue { get; set; }
}
