using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.History;
using Kilian.Api.Stock;

namespace Kilian.Api.Inventory;

/// <summary>
/// The <c>changes</c> of the run history entries (data-model.md "History"): the location as <c>{id, name}</c>, the inventory date as
/// <c>yyyy-MM-dd</c>.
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

    public static IReadOnlyList<HistoryChange> Booked(MovementRef movement, int articleCount, decimal valueChange) =>
    [
        new HistoryChange("movement", null, JsonSerializer.SerializeToNode(movement, HistoryEndpoints.Json)),
        new HistoryChange("articleCount", null, JsonValue.Create(articleCount)),
        new HistoryChange("valueChange", null, JsonValue.Create(valueChange)),
    ];

    private static (string Field, JsonNode? Value)[] Snapshot(LocationRef location, DateOnly inventoryDate) =>
    [
        ("location", JsonSerializer.SerializeToNode(new { id = location.Id, name = location.Name })),
        ("inventoryDate", JsonValue.Create(inventoryDate.ToString(DateFormat))),
    ];
}
