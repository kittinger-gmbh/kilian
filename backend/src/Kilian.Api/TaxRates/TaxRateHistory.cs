using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.TaxRates;

/// <summary>Builds the <see cref="HistoryEntry.Changes"/> payload per tax-rate event, from the shared <see cref="HistoryChange"/> helper.</summary>
public static class TaxRateHistory
{
    /// <summary><c>percentage</c> and <c>isActive</c>, each with Old = null.</summary>
    public static IReadOnlyList<HistoryChange> Created(TaxRate rate) => HistoryChange.Created(Snapshot(rate));

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated(TaxRate before, TaxRate after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated(TaxRate before, TaxRate after) => IsActiveChange(before, after);

    /// <summary>Both attributes of the deleted rate as old values with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(TaxRate rate) => HistoryChange.Deleted(Snapshot(rate));

    private static IReadOnlyList<HistoryChange> IsActiveChange(TaxRate before, TaxRate after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    private static (string Field, JsonNode? Value)[] Snapshot(TaxRate rate) =>
    [
        ("percentage", JsonValue.Create(rate.Percentage)),
        ("isActive", JsonValue.Create(rate.IsActive)),
    ];
}
