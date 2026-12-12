using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.DiscountLevels;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per discount level event (data-model.md: fields <c>name</c>, <c>percent</c>,
/// <c>isDefault</c>). The default mark is changed by its own endpoint and is therefore not part of an update's changes.
/// </summary>
public static class DiscountLevelHistory
{
    public static IReadOnlyList<HistoryChange> Created(DiscountLevel level) => HistoryChange.Created(Snapshot(level));

    /// <summary>Only <c>name</c> and <c>percent</c>; empty when neither changed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(DiscountLevel before, DiscountLevel after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field is "name" or "percent").ToList();

    /// <summary>Only <c>isDefault</c>, for the mark moved to, cleared from or set on a level by <c>PUT /{id}/default</c>.</summary>
    public static IReadOnlyList<HistoryChange> DefaultChanged(DiscountLevel before, DiscountLevel after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field is "isDefault").ToList();

    public static IReadOnlyList<HistoryChange> Deleted(DiscountLevel level) => HistoryChange.Deleted(Snapshot(level));

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(DiscountLevel level) =>
    [
        ("name", JsonValue.Create(level.Name)),
        ("percent", JsonValue.Create(level.Percent)),
        ("isDefault", JsonValue.Create(level.IsDefault)),
    ];
}
