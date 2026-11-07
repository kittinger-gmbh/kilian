// Pure functions of the booking of a closed run (feature 006, US6, research R8 and R9, data-model "Derived values"). Namespace Kilian.Api.Inventory.
// Implemented in T067; the tests in backend/tests/Kilian.Api.UnitTests/Inventory/InventoryBookingTests.cs pin this API and stay red until then.
//
//   public static class InventoryBooking
//   {
//       // One frozen line per evaluated row, also for rows without a difference (R9). Change = Difference; the ledger gets a row only
//       // where Change != 0. Names, manufacturer number, vendor name, calculation factor, unit value and value basis are copied from the row.
//       // StockBefore = row.Stock, Counted = row.Counted, CountedValue = row.CountedValue. (VendorId snapshot: added with T069.)
//       public static IReadOnlyList<InventoryBookingLine> BookingLines(Guid runId, IReadOnlyList<EvaluationRow> rows);
//
//       // The preview numbers over ALL evaluated rows (not a page): ArticleCount = rows with Difference != 0;
//       // ValueChange = Σ Difference × UnitValue over those rows, rounded to two decimals, midpoint away from zero.
//       public static (int ArticleCount, decimal ValueChange) Preview(IReadOnlyList<EvaluationRow> rows);
//
//       // Lowest stock of one article after the Stichzeitpunkt T for a negative change d (d < 0):
//       //   stockAtCutoff + d + min(0, min prefix sum of laterDeltas)
//       // stockAtCutoff = S(T) (the row's Stock), laterDeltas = the Deltas of the article at the location with EffectiveAt >= T, in
//       // ascending EffectiveAt order (ties by id). An empty list gives stockAtCutoff + d. Only meaningful for d < 0.
//       public static decimal LowestStockAfter(decimal stockAtCutoff, decimal change, IReadOnlyList<decimal> laterDeltas);
//
//       // The "negativeStock" list of the preview (clarification Q3): rows with Difference < 0 whose LowestStockAfter is below 0.
//       // laterDeltasByArticle has an entry per article with later movements; a missing entry means none. Positive differences are never
//       // listed. Ordered like the evaluation: vendor name, article name (ignoring case), article id.
//       public static IReadOnlyList<NegativeStockLine> NegativeStock(
//           IReadOnlyList<EvaluationRow> rows,
//           IReadOnlyDictionary<Guid, IReadOnlyList<decimal>> laterDeltasByArticle);
//   }
//
//   public sealed record NegativeStockLine(Guid ArticleId, string ArticleName, decimal LowestStock);
//
// Rules the tests pin:
// - BookingLines returns one line per row in the input order; no row is dropped, also when Change is 0.
// - Preview counts only rows with a difference other than 0; a row with stock 0 and counted 0 never reaches it.
// - Preview rounds the sum once (not per row) and keeps the sign of the change.
// - LowestStockAfter ignores prefix sums of positive deltas unless they are followed by a decrease (only the minimum prefix counts).

namespace Kilian.Api.Inventory;

/// <summary>An article whose booked decrease would take its stock below 0 after the Stichzeitpunkt (clarification Q3).</summary>
public sealed record NegativeStockLine(Guid ArticleId, string ArticleName, decimal LowestStock);

/// <summary>The pure functions of the booking of a closed run (feature 006, US6, research R8 and R9). See the header above.</summary>
public static class InventoryBooking
{
    /// <summary>One frozen line per evaluated row, also for rows without a difference (R9).</summary>
    public static IReadOnlyList<InventoryBookingLine> BookingLines(Guid runId, IReadOnlyList<EvaluationRow> rows) =>
        rows.Select(row => new InventoryBookingLine
        {
            RunId = runId,
            ArticleId = row.ArticleId,
            ArticleName = row.ArticleName,
            ManufacturerNumber = row.ManufacturerNumber,
            VendorName = row.VendorName,
            CalculationFactor = row.CalculationFactor,
            UnitValue = row.UnitValue,
            ValueBasis = row.ValueBasis,
            StockBefore = row.Stock,
            Counted = row.Counted,
            CountedValue = row.CountedValue,
            Change = row.Difference,
        }).ToList();

    /// <summary>The preview numbers over all evaluated rows: the rows with a difference, and their signed value change rounded once.</summary>
    public static (int ArticleCount, decimal ValueChange) Preview(IReadOnlyList<EvaluationRow> rows)
    {
        var differing = rows.Where(row => row.Difference != 0).ToList();
        var valueChange = differing.Sum(row => row.Difference * row.UnitValue);
        return (differing.Count, decimal.Round(valueChange, 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>The lowest stock of one article after the Stichzeitpunkt for a negative change (see the header).</summary>
    public static decimal LowestStockAfter(decimal stockAtCutoff, decimal change, IReadOnlyList<decimal> laterDeltas)
    {
        var running = 0m;
        var lowestPrefix = 0m;
        foreach (var delta in laterDeltas)
        {
            running += delta;
            lowestPrefix = Math.Min(lowestPrefix, running);
        }

        return stockAtCutoff + change + lowestPrefix;
    }

    /// <summary>The articles whose booked decrease takes the stock below 0, ordered like the evaluation.</summary>
    public static IReadOnlyList<NegativeStockLine> NegativeStock(
        IReadOnlyList<EvaluationRow> rows,
        IReadOnlyDictionary<Guid, IReadOnlyList<decimal>> laterDeltasByArticle)
    {
        var none = Array.Empty<decimal>();
        return rows
            .Where(row => row.Difference < 0)
            .Select(row => (Row: row, Lowest: LowestStockAfter(
                row.Stock,
                row.Difference,
                laterDeltasByArticle.TryGetValue(row.ArticleId, out var deltas) ? deltas : none)))
            .Where(item => item.Lowest < 0)
            .OrderBy(item => item.Row.VendorName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Row.ArticleName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Row.ArticleId)
            .Select(item => new NegativeStockLine(item.Row.ArticleId, item.Row.ArticleName, item.Lowest))
            .ToList();
    }
}
