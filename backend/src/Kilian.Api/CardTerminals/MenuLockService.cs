using System.Security.Cryptography;
using Kilian.Api.SumUp;

namespace Kilian.Api.CardTerminals;

/// <summary>What SumUp's answer to a lock request proves (research R17).</summary>
public enum MenuLockOutcome
{
    /// <summary>2xx: the device has the lock with the new PIN; support is <c>supported</c>.</summary>
    Supported,

    /// <summary>422 "firmware or device model not supported": support is <c>unsupported</c>; this is not a failure.</summary>
    Unsupported,

    /// <summary>Any other failure: proves nothing, support stays as it was.</summary>
    Unproven,
}

/// <summary>The result of one lock attempt.</summary>
/// <param name="Outcome">What the answer proves.</param>
/// <param name="PinVersion">The activated Key Vault version; only for <see cref="MenuLockOutcome.Supported"/>.</param>
/// <param name="Error">The <c>menuLock.error</c> code; only for <see cref="MenuLockOutcome.Unproven"/>.</param>
public sealed record MenuLockAttempt(MenuLockOutcome Outcome, string? PinVersion, string? Error);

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
            // The pending version is never activated, so no terminal row refers to it.
            return result.Failure!.Code is "unsupportedFirmware" or "unsupportedModel"
                ? new MenuLockAttempt(MenuLockOutcome.Unsupported, null, null)
                : new MenuLockAttempt(MenuLockOutcome.Unproven, null, LockErrorOf(result.Failure.Code));
        }

        await pins.ActivateAsync(terminal.Id, version, cancellationToken);
        return new MenuLockAttempt(MenuLockOutcome.Supported, version, null);
    }

    /// <summary>
    /// Applies the table of research R17 to <paramref name="terminal"/>: 2xx sets <c>supported</c>, the lock and the new PIN version and clears
    /// the error; "unsupported" sets <c>unsupported</c> and clears the error but keeps a lock and its PIN version; any other failure stores
    /// the error and changes nothing else. The caller saves.
    /// </summary>
    public static void Apply(CardTerminal terminal, MenuLockAttempt attempt)
    {
        switch (attempt.Outcome)
        {
            case MenuLockOutcome.Supported:
                terminal.MenuLockSupport = MenuLockSupports.Supported;
                terminal.MenuLockActive = true;
                terminal.MenuLockError = null;
                terminal.PinVersion = attempt.PinVersion;
                break;
            case MenuLockOutcome.Unsupported:
                terminal.MenuLockSupport = MenuLockSupports.Unsupported;
                terminal.MenuLockError = null;
                break;
            default:
                terminal.MenuLockError = attempt.Error;
                break;
        }
    }

    /// <summary>The <c>menuLock.error</c> code of a SumUp failure that proved nothing (contract <c>MenuLock</c>).</summary>
    public static string LockErrorOf(string sumUpCode) => sumUpCode switch
    {
        "terminalOffline" => "readerOffline",
        "actionFailed" => "actionFailed",
        "timeout" => "timeout",
        "configuration" => "configuration",
        _ => "serviceUnavailable",
    };
}
