using Microsoft.AspNetCore.Http;

namespace Kilian.Api.CardTerminals;

/// <summary>
/// The 409 refusals of the card terminal administration (contract <c>CardTerminalRefusal</c>, data-model "Refusal codes"): same body shape as
/// <see cref="Pos.PosRefusal"/>, a problem whose <c>code</c> names the reason.
/// </summary>
public static class CardTerminalRefusal
{
    /// <summary>SumUp does not know the pairing code or it was used (404, 409 on create reader).</summary>
    public const string PairingCodeInvalid = "pairingCodeInvalid";

    /// <summary>SumUp reports the terminal offline.</summary>
    public const string TerminalOffline = "terminalOffline";

    /// <summary>SumUp is not reachable.</summary>
    public const string ServiceUnavailable = "serviceUnavailable";

    /// <summary>SumUp refused the credentials or the setup.</summary>
    public const string Configuration = "configuration";

    /// <summary>The terminal is still assigned to registers; <c>registers</c> names them.</summary>
    public const string TerminalAssigned = "terminalAssigned";

    /// <summary>A card payment is active on the terminal.</summary>
    public const string CardPaymentRunning = "cardPaymentRunning";

    /// <summary>The PIN cannot be renewed (terminal offline) or there is none yet.</summary>
    public const string PinUnavailable = "pinUnavailable";

    /// <summary>The PIN cannot be renewed because the menu lock is not active (support not proven or the lock is off).</summary>
    public const string MenuLockUnavailable = "menuLockUnavailable";

    /// <summary>A 409 refusal with <paramref name="code"/> and optional members.</summary>
    public static IResult Of(string code, IReadOnlyDictionary<string, object?>? members = null) => Pos.PosRefusal.Of(code, members);

    /// <summary>The refusal for a terminal that is still assigned to <paramref name="registers"/> (names).</summary>
    public static IResult Assigned(IReadOnlyList<string> registers) =>
        Of(TerminalAssigned, new Dictionary<string, object?> { ["registers"] = registers });
}
