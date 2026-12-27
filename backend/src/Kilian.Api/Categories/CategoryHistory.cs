using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.History;

namespace Kilian.Api.Categories;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per category event. The parent and the proceeds account are snapshots (<see cref="Category.Parent"/> and
/// <see cref="Category.ProceedsAccount"/> must be loaded), so the history stays readable after renames and deletions.
/// A top-level category has no <c>parent</c> field.
/// </summary>
public static class CategoryHistory
{
    /// <summary><c>name</c>, <c>parent</c> (subcategories only), <c>proceedsAccount</c> (not for the built-in category), <c>noCustomerDiscount</c> and <c>isActive</c>, each with Old = null.</summary>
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
        var (historyEvent, changes, causedById, causedByName) = StatusParts(before, after, target);
        return HistoryWriter.Create(HistoryEntityType.Category, after.Id, historyEvent, actorId, actorName, at, changes, causedById, causedByName);
    }

    /// <summary>The same entry as <see cref="StatusEntry"/>, added to <paramref name="db"/>.</summary>
    public static HistoryEntry AddStatusEntry(KilianDbContext db, Category before, Category after, Category target, DateTimeOffset at, string actorId, string actorName)
    {
        var (historyEvent, changes, causedById, causedByName) = StatusParts(before, after, target);
        return HistoryWriter.Add(db, HistoryEntityType.Category, after.Id, historyEvent, actorId, actorName, at, changes, causedById, causedByName);
    }

    private static (HistoryEvent Event, IReadOnlyList<HistoryChange> Changes, Guid? CausedById, string? CausedByName) StatusParts(Category before, Category after, Category target)
    {
        var reactivated = after.IsActive;
        var cascaded = before.Id != target.Id;
        return (
            reactivated ? HistoryEvent.Reactivated : HistoryEvent.Deactivated,
            reactivated ? Reactivated(before, after) : Deactivated(before, after),
            cascaded ? target.Id : null,
            cascaded ? CategoryDisplayName.Of(target.Name, target.Parent?.Name) : null);
    }

    private static IReadOnlyList<HistoryChange> IsActiveChange(Category before, Category after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    private static (string Field, JsonNode? Value)[] Snapshot(Category category)
    {
        var attributes = new List<(string Field, JsonNode? Value)> { ("name", JsonValue.Create(category.Name)) };
        if (category.ParentId is not null)
        {
            attributes.Add(("parent", new JsonObject { ["id"] = category.ParentId, ["name"] = category.Parent!.Name }));
        }

        // The built-in category has no account and therefore no such field (feature 017); every other one must have it loaded.
        if (category.ProceedsAccountId is not null)
        {
            var account = category.ProceedsAccount ?? throw new InvalidOperationException($"The account of category {category.Id} is not loaded.");
            attributes.Add(("proceedsAccount", new JsonObject
            {
                ["id"] = account.Id,
                ["accountNumber"] = (int)account.AccountNumber,
                ["name"] = account.Name,
            }));
        }

        attributes.Add(("noCustomerDiscount", JsonValue.Create(category.NoCustomerDiscount)));
        attributes.Add(("isActive", JsonValue.Create(category.IsActive)));
        return [.. attributes];
    }
}
