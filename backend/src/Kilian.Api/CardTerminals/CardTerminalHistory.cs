using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.CardTerminals;

/// <summary>
/// The <see cref="HistoryEntry.Changes"/> payloads of a card terminal (feature 013, <c>HistoryEntityType.CardTerminal</c>, data-model "History").
/// Fields: <c>name</c>, <c>isActive</c>, <c>menuLockError</c> (a failure that proved nothing: <c>readerOffline</c>, <c>actionFailed</c>,
/// <c>timeout</c>, <c>serviceUnavailable</c>, <c>configuration</c>; never a firmware or model code, which only sets the support state).
/// A PIN is never part of a payload.
/// </summary>
public static class CardTerminalHistory
{
    public static IReadOnlyList<HistoryChange> Created(string name) => HistoryChange.Created([("name", JsonValue.Create(name))]);

    public static IReadOnlyList<HistoryChange> Renamed(string before, string after) =>
        HistoryChange.Changed([("name", JsonValue.Create(before))], [("name", JsonValue.Create(after))]);

    public static IReadOnlyList<HistoryChange> Activation(bool before, bool after) =>
        HistoryChange.Changed([("isActive", JsonValue.Create(before))], [("isActive", JsonValue.Create(after))]);

    /// <summary>The lock error before and after an attempt; empty when the lock stays the same (for example a successful retry).</summary>
    public static IReadOnlyList<HistoryChange> LockError(string? before, string? after) =>
        HistoryChange.Changed([("menuLockError", JsonValue.Create(before))], [("menuLockError", JsonValue.Create(after))]);

    public static IReadOnlyList<HistoryChange> Deleted(string name) => HistoryChange.Deleted([("name", JsonValue.Create(name))]);

    /// <summary>The events without changed fields (<c>pinViewed</c>, <c>pinRenewed</c>).</summary>
    public static IReadOnlyList<HistoryChange> None => [];
}
