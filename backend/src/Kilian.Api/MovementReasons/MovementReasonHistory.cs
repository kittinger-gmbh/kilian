using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.MovementReasons;

/// <summary>Builds the <see cref="HistoryEntry.Changes"/> payload of a movement reason (data-model.md "History": <c>name</c>, <c>isActive</c>, <c>correctionDirection</c>).</summary>
public static class MovementReasonHistory
{
    public static IReadOnlyList<HistoryChange> Created(MovementReason reason) => HistoryChange.Created(Snapshot(reason.Name, reason.IsActive, reason.CorrectionDirection));

    /// <summary>Only the name and the correction direction. Empty when neither changed.</summary>
    public static IReadOnlyList<HistoryChange> Edited(string oldName, CorrectionDirection oldDirection, string newName, CorrectionDirection newDirection) =>
        HistoryChange.Changed(Snapshot(oldName, true, oldDirection), Snapshot(newName, true, newDirection))
            .Where(change => change.Field is "name" or "correctionDirection").ToList();

    public static IReadOnlyList<HistoryChange> Deactivated() =>
        HistoryChange.Changed(Snapshot("", true, CorrectionDirection.Both), Snapshot("", false, CorrectionDirection.Both)).Where(change => change.Field == "isActive").ToList();

    public static IReadOnlyList<HistoryChange> Reactivated() =>
        HistoryChange.Changed(Snapshot("", false, CorrectionDirection.Both), Snapshot("", true, CorrectionDirection.Both)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Every tracked attribute of the deleted reason as old value with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(MovementReason reason) => HistoryChange.Deleted(Snapshot(reason.Name, reason.IsActive, reason.CorrectionDirection));

    private static (string Field, JsonNode? Value)[] Snapshot(string name, bool isActive, CorrectionDirection direction) =>
    [
        ("name", JsonValue.Create(name)),
        ("isActive", JsonValue.Create(isActive)),
        ("correctionDirection", JsonValue.Create(CorrectionDirections.Name(direction))),
    ];
}
