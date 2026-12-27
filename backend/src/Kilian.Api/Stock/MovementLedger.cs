using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Stock;

/// <summary>
/// The stock ledger rows a movement books when it is finalized (research R5, data-model "StockEntry") and the history changes of
/// the <c>Finalized</c> entry. Each type has its own method; the finalizer picks it by type (<c>MovementFinalizer.LedgerFor</c>).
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

    /// <summary>
    /// Per line with a count above zero: <c>−count</c> at the source and <c>+count</c> at the destination (data-model "StockEntry"). The
    /// caller has validated the movement (source and destination set, every line has an article and a count).
    /// </summary>
    public static IReadOnlyList<StockEntry> ForTransfer(StockMovement movement)
    {
        var entries = new List<StockEntry>();
        foreach (var line in movement.Lines.Where(l => l.Quantity is > 0))
        {
            var quantity = line.Quantity!.Value;
            entries.Add(Entry(movement, line.ArticleId!.Value, movement.SourceLocationId!.Value, -quantity));
            entries.Add(Entry(movement, line.ArticleId!.Value, movement.DestinationLocationId!.Value, quantity));
        }

        return entries;
    }

    /// <summary>
    /// The signed change of each line at the line's location; a line whose change is zero books nothing (a finalized correction has no
    /// zero change, the finalizer refuses it).
    /// </summary>
    public static IReadOnlyList<StockEntry> ForCorrection(StockMovement movement) =>
        movement.Lines
            .Where(line => line.Quantity is { } change && change != 0m)
            .Select(line => Entry(movement, line.ArticleId!.Value, line.LocationId!.Value, line.Quantity!.Value))
            .ToList();

    /// <summary>
    /// One row per line of a sale movement (feature 010, research R8): <c>−quantity</c> at the source location, so a sold count lowers the
    /// stock and a returned (negative) count raises it. Commission articles have no stock and get no row (feature 017, research R7), and
    /// neither does a line whose summed count is 0.
    /// </summary>
    public static IReadOnlyList<StockEntry> ForSale(StockMovement movement, IReadOnlySet<Guid> commissionArticleIds) =>
        movement.Lines
            .Where(line => line.Quantity!.Value != 0m && !commissionArticleIds.Contains(line.ArticleId!.Value))
            .Select(line => Entry(movement, line.ArticleId!.Value, movement.SourceLocationId!.Value, -line.Quantity!.Value))
            .ToList();

    /// <summary>
    /// The lines of a revert (research R7): one line per ledger row of the original, with the opposite change at the row's article and
    /// location, entered as a change against the current stock of that pair. A transfer's revert therefore adds back at the source and
    /// takes from the destination.
    /// </summary>
    public static IReadOnlyList<DocumentLine> RevertLines(IEnumerable<StockEntry> entries, Func<Guid, Guid, decimal> currentStock) =>
        entries
            .Select(entry => new DocumentLine(
                Guid.CreateVersion7(),
                entry.ArticleId,
                entry.LocationId,
                -entry.Delta,
                EnteredAs.Change,
                currentStock(entry.ArticleId, entry.LocationId),
                []))
            .ToList();

    /// <summary>
    /// The <c>Finalized</c> history changes: the number of lines and the total quantity (data-model "History"). A delivery's total is the
    /// sum of its counts, a transfer's the sum of its counts, a correction's the sum of the absolute changes.
    /// </summary>
    public static IReadOnlyList<HistoryChange> FinalizedChanges(StockMovement movement)
    {
        var total = movement.Type switch
        {
            MovementType.Delivery => movement.Lines.Sum(line => line.Counts.Sum(count => count.Quantity)),
            MovementType.Transfer => movement.Lines.Sum(line => line.Quantity ?? 0m),
            _ => movement.Lines.Sum(line => Math.Abs(line.Quantity ?? 0m)),
        };
        return HistoryChange.Created(
        [
            ("lineCount", JsonValue.Create(movement.Lines.Count)),
            ("totalQuantity", JsonValue.Create(total)),
        ]);
    }

    private static StockEntry Entry(StockMovement movement, Guid articleId, Guid locationId, decimal delta) => new()
    {
        MovementId = movement.Id,
        ArticleId = articleId,
        LocationId = locationId,
        Delta = delta,
    };
}
