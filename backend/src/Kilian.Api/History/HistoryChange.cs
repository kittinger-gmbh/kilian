using System.Text.Json.Nodes;

namespace Kilian.Api.History;

/// <summary>
/// One attribute change; serialized as <c>{field, old, new}</c> with values in their JSON types (objects for reference snapshots).
/// Article changes use the field <c>mainEan</c> (the normalised EAN string or <c>null</c>) for a switch of the main EAN (feature 006).
/// </summary>
public sealed record HistoryChange(string Field, JsonNode? Old, JsonNode? New)
{
    /// <summary>Every field with Old = null.</summary>
    public static IReadOnlyList<HistoryChange> Created(IReadOnlyList<(string Field, JsonNode? Value)> after) =>
        Diff(null, after);

    /// <summary>Every field with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(IReadOnlyList<(string Field, JsonNode? Value)> before) =>
        before.Select(attribute => new HistoryChange(attribute.Field, attribute.Value?.DeepClone(), null)).ToList();

    /// <summary>Only the fields whose value differs, in the order of <paramref name="after"/>; empty when nothing changed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(
        IReadOnlyList<(string Field, JsonNode? Value)> before,
        IReadOnlyList<(string Field, JsonNode? Value)> after) => Diff(before, after);

    /// <summary>Lists attributes whose value differs; a null <paramref name="before"/> lists all with old = null.</summary>
    public static IReadOnlyList<HistoryChange> Diff(
        IReadOnlyList<(string Field, JsonNode? Value)>? before,
        IReadOnlyList<(string Field, JsonNode? Value)> after)
    {
        var changes = new List<HistoryChange>();
        foreach (var (field, newValue) in after)
        {
            JsonNode? oldValue = null;
            if (before is not null)
            {
                var previous = before.Where(b => b.Field == field).ToList();
                oldValue = previous.Count == 1 ? previous[0].Value : null;
            }

            if (before is null || !JsonNode.DeepEquals(oldValue, newValue))
            {
                changes.Add(new HistoryChange(field, oldValue?.DeepClone(), newValue?.DeepClone()));
            }
        }

        return changes;
    }
}
