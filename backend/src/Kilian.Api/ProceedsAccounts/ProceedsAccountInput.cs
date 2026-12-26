using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>
/// Request body for creating an account: a proceeds account (4000 to 4999, tax rate required), an asset account (2000 to 2999) or a
/// Verrechnungskonto (3000 to 3999, feature 017), the last two without tax rate. Validation returns error codes, not prose.
/// </summary>
public sealed record ProceedsAccountInput(decimal? AccountNumber, string? Name, Guid? TaxRateId)
{
    public const int MinAssetNumber = 2000;
    public const int MaxAssetNumber = 2999;
    public const int MinClearingNumber = 3000;
    public const int MaxClearingNumber = 3999;
    public const int MinNumber = 4000;
    public const int MaxNumber = 4999;

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Reads the body leniently: missing, <c>null</c> or a value of the wrong JSON type counts as absent (code <c>required</c>).</summary>
    public static ProceedsAccountInput From(JsonElement root) =>
        new(
            JsonBody.GetDecimal(root, "accountNumber"),
            JsonBody.GetString(root, "name"),
            Guid.TryParse(JsonBody.GetString(root, "taxRateId"), out var taxRateId) ? taxRateId : null);

    /// <summary>The validated account number; only call when <see cref="Validate"/> returned no error.</summary>
    [JsonIgnore]
    public short Number => (short)AccountNumber!.Value;

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (ValidateNumber(AccountNumber) is { } numberError)
        {
            errors["accountNumber"] = [numberError];
        }

        if (ValidateName(TrimmedName) is { } nameError)
        {
            errors["name"] = [nameError];
        }

        // The tax rate rule depends on the kind: asset and clearing numbers take none, every other number (also a missing or invalid one) needs one.
        var withoutRate = AccountNumber is >= MinAssetNumber and <= MaxClearingNumber;
        if (withoutRate && TaxRateId is not null)
        {
            errors["taxRateId"] = ["notAllowed"];
        }
        else if (!withoutRate && TaxRateId is null)
        {
            errors["taxRateId"] = ["required"];
        }

        return errors;
    }

    /// <summary>Shared by the create and the update input: required, tooLong, invalidCharacters for an already trimmed name.</summary>
    internal static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        if (name.Length > ProceedsAccount.NameMaxLength)
        {
            return "tooLong";
        }

        return name.Any(char.IsControl) ? "invalidCharacters" : null;
    }

    private static string? ValidateNumber(decimal? number)
    {
        if (number is not { } value)
        {
            return "required";
        }

        // A value outside all ranges is reported as such even when it also has a fraction. The ranges join: 2000 to 4999.
        if (value is < MinAssetNumber or > MaxNumber)
        {
            return "outOfRange";
        }

        return value % 1 != 0 ? "invalidFormat" : null;
    }
}
