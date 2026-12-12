using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Hosting;

namespace Kilian.Api.DiscountLevels;

/// <summary>Request body for creating or changing a discount level. Validation returns error codes, not prose (data-model.md).</summary>
public sealed record DiscountLevelInput(string? Name, decimal? Percent)
{
    public const decimal MinPercent = 0m;
    public const decimal MaxPercent = 100m;

    [JsonIgnore]
    public string? TrimmedName => Name?.Trim();

    /// <summary>Reads the body leniently: a missing or non-numeric percent counts as absent, so it is reported as <c>required</c>.</summary>
    public static DiscountLevelInput From(JsonElement root) =>
        new(JsonBody.GetString(root, "name"), JsonBody.GetDecimal(root, "percent"));

    /// <summary>Field name to error codes; empty when valid. At most one code per field. A duplicate name is found by the endpoint, not here.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        var nameError = ValidateName(TrimmedName);
        if (nameError is not null)
        {
            errors["name"] = [nameError];
        }

        var percentError = ValidatePercent(Percent);
        if (percentError is not null)
        {
            errors["percent"] = [percentError];
        }

        return errors;
    }

    private static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "required";
        }

        return name.Length > DiscountLevel.NameMaxLength ? "tooLong" : null;
    }

    private static string? ValidatePercent(decimal? percent)
    {
        if (percent is not { } value)
        {
            return "required";
        }

        if (value is < MinPercent or > MaxPercent)
        {
            return "outOfRange";
        }

        // Two decimal places at most (column decimal(5,2)).
        return value * 100 % 1 != 0 ? "tooManyDecimals" : null;
    }
}
