using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.StockLocations;

/// <summary>Builds the <see cref="HistoryEntry.Changes"/> payload of a stock location (data-model.md "History": <c>name</c>, <c>isActive</c>).</summary>
public static class StockLocationHistory
{
    public static IReadOnlyList<HistoryChange> Created(StockLocation location) => HistoryChange.Created(Snapshot(location.Name, location.IsActive));

    /// <summary>Only the name; <c>isActive</c> is never listed here. Empty when the name did not change.</summary>
    public static IReadOnlyList<HistoryChange> Renamed(string oldName, string newName) =>
        HistoryChange.Changed(Snapshot(oldName, true), Snapshot(newName, true)).Where(change => change.Field == "name").ToList();

    /// <summary>The single <c>isActive</c> change true to false.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated() =>
        HistoryChange.Changed(Snapshot("", true), Snapshot("", false)).Where(change => change.Field == "isActive").ToList();

    /// <summary>The single <c>isActive</c> change false to true.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated() =>
        HistoryChange.Changed(Snapshot("", false), Snapshot("", true)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Every tracked attribute of the deleted location as old value with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(StockLocation location) => HistoryChange.Deleted(Snapshot(location.Name, location.IsActive));

    private static (string Field, JsonNode? Value)[] Snapshot(string name, bool isActive) =>
    [
        ("name", JsonValue.Create(name)),
        ("isActive", JsonValue.Create(isActive)),
    ];
}
