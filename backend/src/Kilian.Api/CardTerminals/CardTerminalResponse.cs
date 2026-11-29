using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.SumUp;

namespace Kilian.Api.CardTerminals;

/// <summary>The <c>CardTerminalSummary</c> schema: what the register tiles, the register details and the payment screen show. Never a PIN.</summary>
public sealed record CardTerminalSummaryResponse(Guid Id, string Name, string Status);

/// <summary>The <c>MenuLock</c> schema: whether the device's menu lock is on, and the last failure while it is not.</summary>
public sealed record MenuLockResponse(bool Active, string? Error);

/// <summary>A register that uses the terminal (<c>registers</c> items of the terminal).</summary>
public sealed record AssignedRegisterResponse(Guid Id, string Name);

/// <summary>The <c>CardTerminal</c> schema: the summary plus activation, menu lock, assigned registers and the ETag for <c>If-Match</c>.</summary>
public sealed record CardTerminalResponse(
    Guid Id,
    string Name,
    string Status,
    bool IsActive,
    MenuLockResponse MenuLock,
    IReadOnlyList<AssignedRegisterResponse> Registers,
    string Etag);

/// <summary>
/// The <c>CardTerminalDetails</c> schema: the terminal plus the device as SumUp reports it, the created and last-changed stamps. The stamps'
/// <c>by</c> is shown to <c>cardTerminals.manage</c> only, which is the only permission the terminal endpoints need.
/// </summary>
public sealed record CardTerminalDetailsResponse(
    Guid Id,
    string Name,
    string Status,
    bool IsActive,
    MenuLockResponse MenuLock,
    IReadOnlyList<AssignedRegisterResponse> Registers,
    string Etag,
    string DeviceModel,
    string? DeviceIdentifier,
    string? FirmwareVersion,
    int? BatteryLevel,
    string? ConnectionType,
    DateTimeOffset? LastActivity,
    bool? UnpairedAtSumUp,
    ChangeStamp Created,
    ChangeStamp LastChanged);

/// <summary>The 409 body of a card terminal refusal (contract <c>CardTerminalRefusal</c>): <c>code</c>, and <c>registers</c> for <c>terminalAssigned</c>.</summary>
public sealed record CardTerminalRefusalBody(string Code, IReadOnlyList<string>? Registers);

/// <summary>The <c>CardTerminalPin</c> schema: the 4-digit menu PIN, only ever in the responses of the two PIN endpoints (no-store).</summary>
public sealed record CardTerminalPinResponse(string Pin);

/// <summary>The response mapping of card terminals (shared with the register responses).</summary>
public static class CardTerminalResponses
{
    public static CardTerminalSummaryResponse Summary(CardTerminal terminal, CardTerminalStatusInfo status) =>
        new(terminal.Id, terminal.Name, status.Status);

    public static MenuLockResponse MenuLockOf(CardTerminal terminal) => new(terminal.MenuLockActive, terminal.MenuLockError);

    public static CardTerminalResponse Item(CardTerminal terminal, CardTerminalStatusInfo status, IReadOnlyList<AssignedRegisterResponse> registers) =>
        new(
            terminal.Id,
            terminal.Name,
            status.Status,
            terminal.IsActive,
            MenuLockOf(terminal),
            registers,
            ETags.Format(terminal.RowVersion));

    public static CardTerminalDetailsResponse Details(
        CardTerminal terminal,
        CardTerminalStatusInfo status,
        IReadOnlyList<AssignedRegisterResponse> registers,
        ChangeStamp created,
        ChangeStamp lastChanged)
    {
        var reader = status.Reader;
        return new CardTerminalDetailsResponse(
            terminal.Id,
            terminal.Name,
            status.Status,
            terminal.IsActive,
            MenuLockOf(terminal),
            registers,
            ETags.Format(terminal.RowVersion),
            terminal.DeviceModel,
            terminal.DeviceIdentifier,
            reader?.FirmwareVersion,
            reader?.BatteryLevel is { } battery ? (int)Math.Round(battery) : null,
            reader?.ConnectionType,
            reader?.LastActivity,
            status.UnpairedAtSumUp,
            created,
            lastChanged);
    }
}
