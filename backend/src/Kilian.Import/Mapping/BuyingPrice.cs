using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Report;

namespace Kilian.Import.Mapping;

/// <summary>The buying price of a surviving article and where it came from (null source = the old value was kept).</summary>
/// <param name="Price">The price; null when neither the old price, a stocktake nor a selling price with a factor gives one.</param>
/// <param name="Source">Null when kept; otherwise <c>Inventur {year}</c> or <c>aus Verkaufspreis</c>.</param>
public sealed record BuyingPriceResult(decimal? Price, string? Source);

/// <summary>
/// Derives the buying price of a surviving article whose old price is missing or not above zero (research R13): the newest stocktake
/// price of the group, else the selling price divided by the merged vendor's factor, rounded to cents (at least 0.01). Each derivation
/// is a <c>buyingPriceDerived</c> warning.
/// </summary>
public static class BuyingPrice
{
    /// <summary>Derives the buying price.</summary>
    /// <param name="group">The article group; its survivor's prices are used, the stocktake rows of all members count.</param>
    /// <param name="stocktakePrices">All stocktake prices above zero.</param>
    /// <param name="factor">The calculation factor of the merged vendor; null when unknown.</param>
    /// <param name="findings">Receives the <c>buyingPriceDerived</c> warning when a price is derived.</param>
    /// <returns>The price and its source.</returns>
    public static BuyingPriceResult Derive(
        ArticleGroup group,
        IReadOnlyList<LegacyStocktakePrice> stocktakePrices,
        decimal? factor,
        Findings findings)
    {
        var survivor = group.Survivor;
        if (survivor.BuyingPrice is > 0m)
        {
            return new BuyingPriceResult(survivor.BuyingPrice, null);
        }

        var memberIds = group.Members.Select(member => member.OldId).ToHashSet();
        var stocktake = stocktakePrices
            .Where(row => memberIds.Contains(row.ArticleOldId) && row.Price > 0m)
            .OrderByDescending(row => row.Timestamp)
            .FirstOrDefault();

        if (stocktake is not null)
        {
            var source = $"Inventur {stocktake.Timestamp.Year}";
            Warn(findings, survivor, stocktake.Price, source);
            return new BuyingPriceResult(stocktake.Price, source);
        }

        if (survivor.SellingPrice is not > 0m || factor is not > 0m)
        {
            return new BuyingPriceResult(null, null);
        }

        var derived = Math.Max(0.01m, Math.Round(survivor.SellingPrice.Value / factor.Value, 2, MidpointRounding.AwayFromZero));
        const string sellingSource = "aus Verkaufspreis";
        Warn(findings, survivor, derived, sellingSource);
        return new BuyingPriceResult(derived, sellingSource);
    }

    private static void Warn(Findings findings, LegacyArticle survivor, decimal price, string source) =>
        findings.Add(new Finding(
            FindingSeverity.Warning,
            "buyingPriceDerived",
            [survivor.OldId],
            TextCleaner.Clean(survivor.Name).Text,
            price.ToString("#,##0.00", ReportFormat.Culture),
            $"Der Einkaufspreis fehlt oder ist nicht größer als 0; übernommen wird {price.ToString("#,##0.00", ReportFormat.Culture)} ({source})."));
}
