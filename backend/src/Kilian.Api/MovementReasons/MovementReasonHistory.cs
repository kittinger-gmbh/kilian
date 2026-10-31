using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.MovementReasons;

/// <summary>Builds the <see cref="HistoryEntry.Changes"/> payload of a movement reason (data-model.md "History": <c>name</c>, <c>isActive</c>).</summary>
public static class MovementReasonHistory
{
    public static IReadOnlyList<HistoryChange> Created(MovementReason reason) => HistoryChange.Created(Snapshot(reason.Name, reason.IsActive));

    /// <summary>Only the name. Empty when the name did not change.</summary>
    public static IReadOnlyList<HistoryChange> Renamed(string oldName, string newName) =>
        HistoryChange.Changed(Snapshot(oldName, true), Snapshot(newName, true)).Where(change => change.Field == "name").ToList();

    public static IReadOnlyList<HistoryChange> Deactivated() =>
        HistoryChange.Changed(Snapshot("", true), Snapshot("", false)).Where(change => change.Field == "isActive").ToList();

    public static IReadOnlyList<HistoryChange> Reactivated() =>
        HistoryChange.Changed(Snapshot("", false), Snapshot("", true)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Every tracked attribute of the deleted reason as old value with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(MovementReason reason) => HistoryChange.Deleted(Snapshot(reason.Name, reason.IsActive));

    private static (string Field, JsonNode? Value)[] Snapshot(string name, bool isActive) =>
    [
        ("name", JsonValue.Create(name)),
        ("isActive", JsonValue.Create(isActive)),
    ];
}
