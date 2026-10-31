using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Stock;

/// <summary>
/// The stock ledger rows a movement books when it is finalized (research R5, data-model "StockEntry") and the history changes of
/// the <c>Finalized</c> entry. Only the delivery rules exist yet; transfers (T071) and corrections (T078) add their own methods.
/// </summary>
public static class MovementLedger
{
    /// <summary>
    /// One <c>+count</c> row per (line, location) of a delivery with a count above zero. Empty and zero counts book nothing.
    /// The caller has validated the movement (every line has an article, FR-009).
    /// </summary>
    public static IReadOnlyList<StockEntry> ForDelivery(StockMovement movement) =>
        movement.Lines
            .SelectMany(line => line.Counts
                .Where(count => count.Quantity > 0)
                .Select(count => new StockEntry
                {
                    MovementId = movement.Id,
                    ArticleId = line.ArticleId!.Value,
                    LocationId = count.LocationId,
                    Delta = count.Quantity,
                }))
            .ToList();

    /// <summary>The <c>Finalized</c> history changes: the number of lines and the sum of all counts (data-model "History").</summary>
    public static IReadOnlyList<HistoryChange> FinalizedChanges(StockMovement movement)
    {
        var total = movement.Lines.Sum(line => line.Counts.Sum(count => count.Quantity));
        return HistoryChange.Created(
        [
            ("lineCount", JsonValue.Create(movement.Lines.Count)),
            ("totalQuantity", JsonValue.Create(total)),
        ]);
    }
}
