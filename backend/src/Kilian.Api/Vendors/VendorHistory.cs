using System.Text.Json.Nodes;

namespace Kilian.Api.Vendors;

/// <summary>One attribute change; serialized as <c>{field, old, new}</c> with values in their JSON types.</summary>
public sealed record VendorChange(string Field, JsonNode? Old, JsonNode? New);

/// <summary>
/// Builds the <see cref="VendorHistoryEntry.Changes"/> payload per event. Later events (Changed, Deactivated,
/// Reactivated, Deleted) add builders here, reusing <see cref="Attributes"/> and <see cref="Diff"/>.
/// </summary>
public static class VendorHistory
{
    public static IReadOnlyList<VendorChange> Created(Vendor vendor) => Diff(null, vendor);

    /// <summary>Name and calculation factor changes in one list; <c>isActive</c> is never listed. Empty when nothing changed.</summary>
    public static IReadOnlyList<VendorChange> Changed(Vendor before, Vendor after) =>
        Diff(before, after).Where(change => change.Field != "isActive").ToList();

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<VendorChange> Deactivated(Vendor before, Vendor after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<VendorChange> Reactivated(Vendor before, Vendor after) => IsActiveChange(before, after);

    private static IReadOnlyList<VendorChange> IsActiveChange(Vendor before, Vendor after) =>
        Diff(before, after).Where(change => change.Field == "isActive").ToList();

    /// <summary>Every tracked attribute of the deleted vendor as old value with New = null, including <c>isActive</c>.</summary>
    public static IReadOnlyList<VendorChange> Deleted(Vendor vendor) =>
        Attributes.Select(attribute => new VendorChange(attribute.Field, attribute.Get(vendor), null)).ToList();

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static readonly (string Field, Func<Vendor, JsonNode?> Get)[] Attributes =
    [
        ("name", v => JsonValue.Create(v.Name)),
        ("calculationFactor", v => JsonValue.Create(v.CalculationFactor)),
        ("isActive", v => JsonValue.Create(v.IsActive)),
    ];

    /// <summary>Lists attributes whose value differs; a null <paramref name="before"/> lists all with old = null.</summary>
    internal static IReadOnlyList<VendorChange> Diff(Vendor? before, Vendor after)
    {
        var changes = new List<VendorChange>();
        foreach (var (field, get) in Attributes)
        {
            var oldValue = before is null ? null : get(before);
            var newValue = get(after);
            if (before is null || !JsonNode.DeepEquals(oldValue, newValue))
            {
                changes.Add(new VendorChange(field, oldValue, newValue));
            }
        }

        return changes;
    }
}
