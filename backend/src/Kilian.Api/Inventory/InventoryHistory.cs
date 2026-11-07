using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.History;
using Kilian.Api.Stock;

namespace Kilian.Api.Inventory;

/// <summary>
/// The <c>changes</c> of the run history entries (data-model.md "History"): the location as <c>{id, name}</c>, the inventory date as
/// <c>yyyy-MM-dd</c>. Reopening revalues nothing yet, so its <c>revaluedEntries</c> is 0 until the revaluation (T070) fills it.
/// </summary>
internal static class InventoryHistory
{
    public const string DateFormat = "yyyy-MM-dd";

    public static IReadOnlyList<HistoryChange> Created(LocationRef location, DateOnly inventoryDate) =>
        HistoryChange.Created(Snapshot(location, inventoryDate));

    /// <summary>Only the fields that differ; empty when nothing changed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(LocationRef before, DateOnly beforeDate, LocationRef after, DateOnly afterDate) =>
        HistoryChange.Changed(Snapshot(before, beforeDate), Snapshot(after, afterDate));

    public static IReadOnlyList<HistoryChange> Reopened(int revaluedEntries) =>
        [new HistoryChange("revaluedEntries", null, JsonValue.Create(revaluedEntries))];

    private static (string Field, JsonNode? Value)[] Snapshot(LocationRef location, DateOnly inventoryDate) =>
    [
        ("location", JsonSerializer.SerializeToNode(new { id = location.Id, name = location.Name })),
        ("inventoryDate", JsonValue.Create(inventoryDate.ToString(DateFormat))),
    ];
}
