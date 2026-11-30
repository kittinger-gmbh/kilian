using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.CardTerminals;

/// <summary>
/// Request body for pairing a card terminal (contract <c>CardTerminalInput</c>) and the rename body (<c>{ name }</c>). Validation returns error
/// codes, not prose. The pairing code is checked after removing spaces: 8 or 9 letters and digits (data-model "Validation codes").
/// </summary>
public sealed record CardTerminalInput(string? Name, string? PairingCode)
{
    private static readonly System.Text.RegularExpressions.Regex PairingCodeFormat = new("^[A-Za-z0-9]{8,9}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>The pairing code as SumUp expects it: spaces removed, upper case.</summary>
    [JsonIgnore]
    public string? NormalizedPairingCode => PairingCode?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    /// <summary>Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent.</summary>
    public static CardTerminalInput From(JsonElement root) =>
        new(JsonBody.GetString(root, "name"), JsonBody.GetString(root, "pairingCode"));

    /// <summary>The field errors of a pairing request (name and pairing code); empty when valid. Uniqueness of the name is checked by the endpoint.</summary>
    public IReadOnlyDictionary<string, string[]> ValidateNew()
    {
        var errors = ValidateRename().ToDictionary(e => e.Key, e => e.Value);
        var code = NormalizedPairingCode;
        if (string.IsNullOrEmpty(code))
        {
            errors["pairingCode"] = ["required"];
        }
        else if (!PairingCodeFormat.IsMatch(code))
        {
            errors["pairingCode"] = ["format"];
        }

        return errors;
    }

    /// <summary>The field errors of the name alone (<c>required</c>, <c>tooLong</c>); empty when valid.</summary>
    public IReadOnlyDictionary<string, string[]> ValidateRename()
    {
        var errors = new Dictionary<string, string[]>();
        var name = TrimmedName;
        if (string.IsNullOrEmpty(name))
        {
            errors["name"] = ["required"];
        }
        else if (name.Length > CardTerminal.NameMaxLength)
        {
            errors["name"] = ["tooLong"];
        }

        return errors;
    }
}
