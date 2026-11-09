namespace Kilian.Import.Legacy;

/// <summary>A tax rate of the old system (<c>taxRates</c>).</summary>
/// <param name="OldId">The old <c>taxRateId</c>.</param>
/// <param name="Percentage">The rate in percent.</param>
public sealed record LegacyTaxRate(int OldId, int Percentage);

/// <summary>A proceeds account of the old system (<c>accounts</c>).</summary>
/// <param name="AccountNumber">The four-digit account number, or null when the stored value is not numeric.</param>
/// <param name="TaxRateOldId">The old tax rate id.</param>
public sealed record LegacyAccount(int? AccountNumber, int? TaxRateOldId);

/// <summary>A vendor of the old system (<c>vendor</c>).</summary>
/// <param name="OldId">The old <c>vendorID</c>.</param>
/// <param name="Name">The label as stored.</param>
/// <param name="Factor">The calculation factor (<c>calculation</c>), null when the old column is NULL.</param>
public sealed record LegacyVendor(int OldId, string Name, decimal? Factor);

/// <summary>A category of the old system (<c>category</c>).</summary>
/// <param name="OldId">The old <c>categoryID</c>.</param>
/// <param name="ParentOldId">The old parent id, null for a top-level category.</param>
/// <param name="Name">The label as stored.</param>
/// <param name="AccountNumber">The account number of the category, null when missing or not numeric.</param>
public sealed record LegacyCategory(int OldId, int? ParentOldId, string Name, int? AccountNumber);

/// <summary>An article of the old system (<c>article</c>).</summary>
/// <param name="OldId">The old <c>articleID</c>.</param>
/// <param name="Ean">The EAN as stored.</param>
/// <param name="ManufacturerNumber">The manufacturer's article number (<c>manufArt</c>) as stored.</param>
/// <param name="Name">The label as stored.</param>
/// <param name="VendorOldId">The old vendor id.</param>
/// <param name="CategoryOldId">The old category id.</param>
/// <param name="BuyingPrice">The buying price (<c>price_buy</c>).</param>
/// <param name="SellingPrice">The selling price (<c>price_sell</c>).</param>
/// <param name="CreatedAt">The old <c>timestamp</c>, in the old system's local time.</param>
public sealed record LegacyArticle(
    int OldId,
    string? Ean,
    string? ManufacturerNumber,
    string Name,
    int? VendorOldId,
    int? CategoryOldId,
    decimal? BuyingPrice,
    decimal? SellingPrice,
    DateTime CreatedAt);

/// <summary>A storage place or box of the old system (<c>location</c>).</summary>
/// <param name="OldId">The old <c>locationID</c>.</param>
/// <param name="Label">The label.</param>
/// <param name="Barcode">The barcode, used to name an unnamed box.</param>
/// <param name="IsBookkeeping">True for the bookkeeping places 1, 2, 3 and 44, which never become storage places.</param>
public sealed record LegacyLocation(int OldId, string? Label, string? Barcode, bool IsBookkeeping);

/// <summary>A stock movement of the old system (<c>stock</c>).</summary>
/// <param name="OldId">The old <c>stockID</c>.</param>
/// <param name="ArticleOldId">The old <c>articleID</c>.</param>
/// <param name="FromOldId">The source place (<c>locationOut</c>).</param>
/// <param name="ToOldId">The destination place (<c>locationIn</c>).</param>
/// <param name="Amount">The amount, one decimal place; null when the old column is NULL (the row is skipped).</param>
/// <param name="Timestamp">The old <c>timestamp</c>, in the old system's local time.</param>
/// <param name="Comment">The comment, used for grouping only.</param>
/// <param name="User">The old user name, used for grouping only; never written.</param>
public sealed record LegacyMovementRow(
    int OldId,
    int ArticleOldId,
    int FromOldId,
    int ToOldId,
    decimal? Amount,
    DateTime Timestamp,
    string? Comment,
    string? User);

/// <summary>A stocktake price of the old system (<c>inventory</c>, only rows with a price above zero).</summary>
/// <param name="ArticleOldId">The old <c>articleID</c>.</param>
/// <param name="Price">The price.</param>
/// <param name="Timestamp">The old <c>timestamp</c>, in the old system's local time.</param>
public sealed record LegacyStocktakePrice(int ArticleOldId, decimal Price, DateTime Timestamp);

/// <summary>Everything the import reads from the restored backup (data-model "In-memory model").</summary>
/// <param name="TaxRates">All tax rates.</param>
/// <param name="Accounts">All proceeds accounts.</param>
/// <param name="Vendors">All vendors.</param>
/// <param name="Categories">All categories.</param>
/// <param name="Articles">All articles.</param>
/// <param name="Locations">All places and boxes.</param>
/// <param name="Movements">All stock movements.</param>
/// <param name="StocktakePrices">The stocktake prices above zero.</param>
public sealed record LegacyData(
    IReadOnlyList<LegacyTaxRate> TaxRates,
    IReadOnlyList<LegacyAccount> Accounts,
    IReadOnlyList<LegacyVendor> Vendors,
    IReadOnlyList<LegacyCategory> Categories,
    IReadOnlyList<LegacyArticle> Articles,
    IReadOnlyList<LegacyLocation> Locations,
    IReadOnlyList<LegacyMovementRow> Movements,
    IReadOnlyList<LegacyStocktakePrice> StocktakePrices);
