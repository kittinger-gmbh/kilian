using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;

namespace Kilian.Api.Inventory;

/// <summary>The aggregates of a run's entries: distinct articles, number of entries and Σ quantity × valuation rounded to cents.</summary>
public sealed record InventoryTotals(int ArticleCount, int EntryCount, decimal InventoryValue)
{
    public static readonly InventoryTotals None = new(0, 0, 0m);
}

/// <summary>The status names of the API (<c>InventoryStatus</c> in the contract). Stored as <see cref="InventoryStatus"/>.</summary>
public static class InventoryStatusNames
{
    public static string Of(InventoryStatus status) => status switch
    {
        InventoryStatus.Open => "open",
        InventoryStatus.Closed => "closed",
        InventoryStatus.Booked => "booked",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown inventory status."),
    };
}

/// <summary>The <c>InventoryRun</c> schema of the list (the record is named <c>InventoryRunResponse</c> in code).</summary>
public sealed record InventoryRunResponse(
    Guid Id,
    LocationRef Location,
    DateOnly InventoryDate,
    string Status,
    int ArticleCount,
    decimal InventoryValue,
    DateOnly ClosableFrom,
    string Etag)
{
    public static InventoryRunResponse From(InventoryRun run, LocationRef location, InventoryTotals totals, ShopClock shop) =>
        new(run.Id, location, run.InventoryDate, InventoryStatusNames.Of(run.Status), totals.ArticleCount, totals.InventoryValue, shop.ClosableFrom(run.InventoryDate), ETags.Format(run.RowVersion));
}

/// <summary>
/// The <c>InventoryRunDetails</c> schema: the run with its Stichzeitpunkt (the last instant of the Stichtag in the shop's time zone), the
/// close date, whether entries lock location and date, the booking, and the stamps. <see cref="Movement"/> is set once the run is booked.
/// </summary>
public sealed record InventoryRunDetails(
    Guid Id,
    LocationRef Location,
    DateOnly InventoryDate,
    string Status,
    int ArticleCount,
    decimal InventoryValue,
    string Etag,
    DateTimeOffset Stichzeitpunkt,
    bool CutoffPassed,
    DateOnly ClosableFrom,
    bool HasEntries,
    MovementRef? Movement,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    ChangeStamp? Booked)
{
    /// <param name="showActor">Whether the caller holds <c>inventory.manage</c>: only those see who acted.</param>
    public static InventoryRunDetails From(InventoryRun run, LocationRef location, InventoryTotals totals, MovementRef? movement, bool showActor, DateTimeOffset now, ShopClock shop) =>
        new(
            run.Id,
            location,
            run.InventoryDate,
            InventoryStatusNames.Of(run.Status),
            totals.ArticleCount,
            totals.InventoryValue,
            ETags.Format(run.RowVersion),
            shop.ToShopTime(run.CutoffAt - TimeSpan.FromTicks(1)),
            now >= run.CutoffAt,
            shop.ClosableFrom(run.InventoryDate),
            totals.EntryCount > 0,
            movement,
            new ChangeStamp(run.CreatedAt, showActor ? run.CreatedByName : null),
            new ChangeStamp(run.LastChangedAt, showActor ? run.LastChangedByName : null),
            run.BookedAt is { } bookedAt ? new ChangeStamp(bookedAt, showActor ? run.BookedByName : null) : null);
}
