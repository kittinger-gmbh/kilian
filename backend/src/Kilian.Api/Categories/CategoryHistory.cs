using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Categories;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per category event. The parent and the proceeds account are snapshots (<see cref="Category.Parent"/> and
/// <see cref="Category.ProceedsAccount"/> must be loaded), so the history stays readable after renames and deletions.
/// A top-level category has no <c>parent</c> field.
/// </summary>
public static class CategoryHistory
{
    /// <summary><c>name</c>, <c>parent</c> (subcategories only), <c>proceedsAccount</c>, <c>noCustomerDiscount</c> and <c>isActive</c>, each with Old = null.</summary>
    public static IReadOnlyList<HistoryChange> Created(Category category) => HistoryChange.Created(Snapshot(category));

    /// <summary>Only <c>name</c>, <c>proceedsAccount</c> and <c>noCustomerDiscount</c> (in one result); empty when none changed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(Category before, Category after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field is "name" or "proceedsAccount" or "noCustomerDiscount").ToList();

    /// <summary>All attributes of the deleted category as old values with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(Category category) => HistoryChange.Deleted(Snapshot(category));

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated(Category before, Category after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated(Category before, Category after) => IsActiveChange(before, after);

    /// <summary>
    /// The entry of one category whose status changed because of an action on <paramref name="target"/> (which may be the
    /// category itself). Cascaded entries carry <c>causedBy</c> with the target's display name at that time, so
    /// <paramref name="target"/>'s <see cref="Category.Parent"/> must be loaded for subcategories.
    /// </summary>
    public static HistoryEntry StatusEntry(Category before, Category after, Category target, DateTimeOffset at, string actorId, string actorName)
    {
        var reactivated = after.IsActive;
        var cascaded = before.Id != target.Id;
        return new HistoryEntry
        {
            EntityType = HistoryEntityType.Category,
            EntityId = after.Id,
            Event = reactivated ? HistoryEvent.Reactivated : HistoryEvent.Deactivated,
            OccurredAt = at,
            ActorId = actorId,
            ActorName = actorName,
            CausedById = cascaded ? target.Id : null,
            CausedByName = cascaded ? CategoryDisplayName.Of(target.Name, target.Parent?.Name) : null,
            Changes = System.Text.Json.JsonSerializer.Serialize(reactivated ? Reactivated(before, after) : Deactivated(before, after), HistoryEndpoints.Json),
        };
    }

    private static IReadOnlyList<HistoryChange> IsActiveChange(Category before, Category after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    private static (string Field, JsonNode? Value)[] Snapshot(Category category)
    {
        var account = category.ProceedsAccount!;
        var attributes = new List<(string Field, JsonNode? Value)> { ("name", JsonValue.Create(category.Name)) };
        if (category.ParentId is not null)
        {
            attributes.Add(("parent", new JsonObject { ["id"] = category.ParentId, ["name"] = category.Parent!.Name }));
        }

        attributes.Add(("proceedsAccount", new JsonObject
        {
            ["id"] = account.Id,
            ["accountNumber"] = (int)account.AccountNumber,
            ["name"] = account.Name,
        }));
        attributes.Add(("noCustomerDiscount", JsonValue.Create(category.NoCustomerDiscount)));
        attributes.Add(("isActive", JsonValue.Create(category.IsActive)));
        return [.. attributes];
    }
}
