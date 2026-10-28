using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.ProceedsAccounts;

/// <summary>Request body for creating a proceeds account. Validation returns error codes, not prose.</summary>
public sealed record ProceedsAccountInput(decimal? AccountNumber, string? Name, Guid? TaxRateId)
{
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

        if (TaxRateId is null)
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

        // A value outside the range is reported as such even when it also has a fraction.
        if (value is < MinNumber or > MaxNumber)
        {
            return "outOfRange";
        }

        return value % 1 != 0 ? "invalidFormat" : null;
    }
}
