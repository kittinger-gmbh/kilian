namespace Kilian.Api.Vendors;

/// <summary>Request body for creating or changing a vendor. Validation returns error codes, not prose.</summary>
public sealed record VendorInput(string? Name, decimal? CalculationFactor)
{
    public const decimal MinFactor = 1.00m;
    public const decimal MaxFactor = 9.99m;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Field name to error codes; empty when valid. At most one code per field.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        var nameError = ValidateName(TrimmedName);
        if (nameError is not null)
        {
            errors["name"] = [nameError];
        }

        var factorError = ValidateFactor(CalculationFactor);
        if (factorError is not null)
        {
            errors["calculationFactor"] = [factorError];
        }

        return errors;
    }

    private static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        if (name.Length > Vendor.NameMaxLength)
        {
            return "tooLong";
        }

        return name.Any(char.IsControl) ? "invalidCharacters" : null;
    }

    private static string? ValidateFactor(decimal? factor)
    {
        if (factor is not { } value)
        {
            return "required";
        }

        if (value is < MinFactor or > MaxFactor)
        {
            return "outOfRange";
        }

        return value * 100 % 1 != 0 ? "tooManyDecimals" : null;
    }
}
