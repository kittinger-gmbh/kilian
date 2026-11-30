using Kilian.Import.Legacy;

namespace Kilian.Import.Tests.Support;

/// <summary>Small in-memory old-system records for the pure check and mapping tests (no database).</summary>
public static class Fixtures
{
    /// <summary>The default old timestamp of an article.</summary>
    public static readonly DateTime Created = new(2020, 1, 1, 8, 0, 0);

    /// <summary>A vendor with factor 2,5 unless told otherwise.</summary>
    public static LegacyVendor Vendor(int id, string name = "Schaut", decimal? factor = 2.5m) => new(id, name, factor);

    /// <summary>A top-level category on account 4000 unless told otherwise.</summary>
    public static LegacyCategory Category(int id, int? parent = null, string name = "Kategorie", int? account = 4000) =>
        new(id, parent, name, account);

    /// <summary>An article of vendor 1 in category 10 with buying price 2 and selling price 5 unless told otherwise.</summary>
    public static LegacyArticle Article(
        int id,
        string name = "Artikel",
        int? vendor = 1,
        int? category = 10,
        decimal? buy = 2m,
        decimal? sell = 5m,
        string? ean = null,
        string? manufacturerNumber = null,
        DateTime? created = null) =>
        new(id, ean, manufacturerNumber, name, vendor, category, buy, sell, created ?? Created);

    /// <summary>A stocktake price row.</summary>
    public static LegacyStocktakePrice Stocktake(int articleId, decimal price, DateTime timestamp) => new(articleId, price, timestamp);

    /// <summary>The old data with the given parts; the defaults are one tax rate, account 4000, vendor 1 and category 10.</summary>
    public static LegacyData Data(
        IReadOnlyList<LegacyVendor>? vendors = null,
        IReadOnlyList<LegacyCategory>? categories = null,
        IReadOnlyList<LegacyArticle>? articles = null,
        IReadOnlyList<LegacyAccount>? accounts = null,
        IReadOnlyList<LegacyTaxRate>? taxRates = null,
        IReadOnlyList<LegacyStocktakePrice>? stocktakePrices = null,
        IReadOnlyList<LegacyLocation>? locations = null,
        IReadOnlyList<LegacyMovementRow>? movements = null)
    {
        IReadOnlyList<LegacyTaxRate> rates = taxRates ?? [new LegacyTaxRate(1, 20)];
        IReadOnlyList<LegacyAccount> accountList = accounts ?? [new LegacyAccount(4000, 1)];
        IReadOnlyList<LegacyVendor> vendorList = vendors ?? [Vendor(1)];
        IReadOnlyList<LegacyCategory> categoryList = categories ?? [Category(10)];
        IReadOnlyList<LegacyArticle> articleList = articles ?? [];
        IReadOnlyList<LegacyStocktakePrice> stocktakeList = stocktakePrices ?? [];

        // The four bookkeeping places with their expected labels unless told otherwise (the import refuses a database without them).
        IReadOnlyList<LegacyLocation> locationList = locations ??
        [
            new LegacyLocation(1, "Einkauf", null, true),
            new LegacyLocation(2, "Verkauf", null, true),
            new LegacyLocation(3, "Korrektur", null, true),
            new LegacyLocation(44, "Shöpping Verkauf", null, true),
        ];
        IReadOnlyList<LegacyMovementRow> movementList = movements ?? [];

        return new LegacyData(rates, accountList, vendorList, categoryList, articleList, locationList, movementList, stocktakeList);
    }
}
