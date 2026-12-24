using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Registers;

/// <summary>
/// The tracked attributes of a register at one moment, with names instead of ids so that the history reads without a lookup
/// (feature 010, <c>HistoryEntityType.Register</c>). <see cref="AccountLabel"/> is the account number and name, for example "2700 – Kasse".
/// </summary>
public sealed record RegisterSnapshot(string Name, string LocationName, string AccountLabel, bool IsActive, string? CardTerminalName = null, string? ReceiptPrinterName = null)
{
    public static string AccountLabelOf(int accountNumber, string accountName) => $"{accountNumber} – {accountName}";
}

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per register event, from the shared <see cref="HistoryChange"/> helper: fields
/// <c>name</c>, <c>location</c>, <c>account</c>, <c>isActive</c> and <c>cardTerminal</c> (the terminal's name; feature 013).
/// </summary>
public static class RegisterHistory
{
    public static IReadOnlyList<HistoryChange> Created(RegisterSnapshot register) => HistoryChange.Created(Snapshot(register));

    /// <summary>Name, location and account changes in one list; <c>isActive</c> is never listed. Empty when nothing changed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(RegisterSnapshot before, RegisterSnapshot after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field != "isActive").ToList();

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated(RegisterSnapshot before, RegisterSnapshot after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated(RegisterSnapshot before, RegisterSnapshot after) => IsActiveChange(before, after);

    /// <summary>Every tracked attribute of the deleted register as old value with New = null, including <c>isActive</c>.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(RegisterSnapshot register) => HistoryChange.Deleted(Snapshot(register));

    private static IReadOnlyList<HistoryChange> IsActiveChange(RegisterSnapshot before, RegisterSnapshot after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(RegisterSnapshot register) =>
    [
        ("name", JsonValue.Create(register.Name)),
        ("location", JsonValue.Create(register.LocationName)),
        ("account", JsonValue.Create(register.AccountLabel)),
        ("receiptPrinter", JsonValue.Create(register.ReceiptPrinterName)),
        ("isActive", JsonValue.Create(register.IsActive)),
        ("cardTerminal", JsonValue.Create(register.CardTerminalName)),
    ];
}
