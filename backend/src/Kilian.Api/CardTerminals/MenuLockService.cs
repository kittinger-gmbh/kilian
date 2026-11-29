using System.Security.Cryptography;
using Kilian.Api.SumUp;

namespace Kilian.Api.CardTerminals;

/// <summary>The outcome of one lock attempt: the PIN version the device now has (on success) and the menu lock error (on failure).</summary>
/// <param name="PinVersion">The activated Key Vault version; <c>null</c> when SumUp refused the lock.</param>
/// <param name="Error">The <c>menuLock.error</c> code; <c>null</c> when the lock is active.</param>
public sealed record MenuLockAttempt(string? PinVersion, string? Error);

/// <summary>
/// The menu lock sequence of research R3, for pairing, "Menüsperre aktivieren" and "PIN neu erzeugen": the new PIN is written as a pending
/// Key Vault version, SumUp sets the lock with it, and only on success the version is activated. The caller stores the result in the
/// database afterwards; this service never does, so no SumUp or Key Vault call runs inside a transaction. The PIN is never logged.
/// </summary>
public sealed class MenuLockService(IPinStore pins, ISumUpClient sumUp)
{
    /// <summary>A new PIN for a terminal whose previous PIN is <paramref name="previous"/> (research R3: never the same, deny list applied).</summary>
    public static string NewPin(string? previous)
    {
        using var rng = RandomNumberGenerator.Create();
        return MenuPin.Generate(previous, rng);
    }

    /// <summary>Runs the sequence for <paramref name="terminal"/> with <paramref name="pin"/>.</summary>
    public async Task<MenuLockAttempt> SetLockAsync(CardTerminal terminal, string pin, CancellationToken cancellationToken)
    {
        var version = await pins.WritePendingAsync(terminal.Id, pin, cancellationToken);
        var result = await sumUp.SetMenuLockAsync(terminal.ReaderId, pin, cancellationToken);
        if (!result.IsSuccess)
        {
            return new MenuLockAttempt(null, LockErrorOf(result.Failure!.Code));
        }

        await pins.ActivateAsync(terminal.Id, version, cancellationToken);
        return new MenuLockAttempt(version, null);
    }

    /// <summary>The <c>menuLock.error</c> code of a SumUp failure code (contract <c>MenuLock</c>).</summary>
    public static string LockErrorOf(string sumUpCode) => sumUpCode switch
    {
        "terminalOffline" => "readerOffline",
        "unsupportedFirmware" => "unsupportedFirmware",
        "unsupportedModel" => "unsupportedModel",
        "actionFailed" => "actionFailed",
        "timeout" => "timeout",
        "configuration" => "configuration",
        _ => "serviceUnavailable",
    };
}
