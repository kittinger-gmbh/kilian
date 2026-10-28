using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Vendors;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per vendor event, from the shared <see cref="HistoryChange"/> helper.
/// </summary>
public static class VendorHistory
{
    public static IReadOnlyList<HistoryChange> Created(Vendor vendor) => HistoryChange.Created(Snapshot(vendor));

    /// <summary>Name and calculation factor changes in one list; <c>isActive</c> is never listed. Empty when nothing changed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(Vendor before, Vendor after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field != "isActive").ToList();

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated(Vendor before, Vendor after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated(Vendor before, Vendor after) => IsActiveChange(before, after);

    private static IReadOnlyList<HistoryChange> IsActiveChange(Vendor before, Vendor after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Every tracked attribute of the deleted vendor as old value with New = null, including <c>isActive</c>.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(Vendor vendor) => HistoryChange.Deleted(Snapshot(vendor));

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(Vendor vendor) =>
    [
        ("name", JsonValue.Create(vendor.Name)),
        ("calculationFactor", JsonValue.Create(vendor.CalculationFactor)),
        ("isActive", JsonValue.Create(vendor.IsActive)),
    ];
}
