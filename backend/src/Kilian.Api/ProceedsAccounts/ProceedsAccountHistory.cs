using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per proceeds-account event. The tax rate is a snapshot
/// <c>{id, percentage}</c> (taken from <see cref="ProceedsAccount.TaxRate"/>, which must be loaded), so the history stays
/// readable after the rate is deleted.
/// </summary>
public static class ProceedsAccountHistory
{
    /// <summary><c>accountNumber</c>, <c>name</c>, <c>taxRate</c> and <c>isActive</c>, each with Old = null.</summary>
    public static IReadOnlyList<HistoryChange> Created(ProceedsAccount account) => HistoryChange.Created(Snapshot(account));

    /// <summary>Only <c>name</c>; empty when it did not change.</summary>
    public static IReadOnlyList<HistoryChange> Changed(ProceedsAccount before, ProceedsAccount after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "name").ToList();

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated(ProceedsAccount before, ProceedsAccount after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated(ProceedsAccount before, ProceedsAccount after) => IsActiveChange(before, after);

    /// <summary>All attributes of the deleted account as old values with New = null.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(ProceedsAccount account) => HistoryChange.Deleted(Snapshot(account));

    private static IReadOnlyList<HistoryChange> IsActiveChange(ProceedsAccount before, ProceedsAccount after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Asset accounts (2000 to 2999) have no tax rate, so the field is left out for them.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(ProceedsAccount account)
    {
        var attributes = new List<(string Field, JsonNode? Value)>
        {
            ("accountNumber", JsonValue.Create((int)account.AccountNumber)),
            ("name", JsonValue.Create(account.Name)),
        };
        if (account.TaxRate is { } rate)
        {
            attributes.Add(("taxRate", new JsonObject { ["id"] = account.TaxRateId, ["percentage"] = rate.Percentage }));
        }

        attributes.Add(("isActive", JsonValue.Create(account.IsActive)));
        return [.. attributes];
    }
}
