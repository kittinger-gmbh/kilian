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
