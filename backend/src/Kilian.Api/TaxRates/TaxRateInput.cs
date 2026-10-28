using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.TaxRates;

/// <summary>Request body for creating a tax rate. Validation returns error codes, not prose.</summary>
public sealed record TaxRateInput(decimal? Percentage)
{
    public const decimal Min = 0m;
    public const decimal Max = 100m;

    /// <summary>Reads <c>percentage</c> leniently: missing, <c>null</c> or a non-number counts as absent (code <c>required</c>).</summary>
    public static TaxRateInput From(JsonElement root) => new(JsonBody.GetDecimal(root, "percentage"));

    /// <summary>Field name to error codes; empty when valid. At most one code per field: required, outOfRange, tooManyDecimals.</summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        var code = ValidatePercentage(Percentage);
        if (code is not null)
        {
            errors["percentage"] = [code];
        }

        return errors;
    }

    private static string? ValidatePercentage(decimal? percentage)
    {
        if (percentage is not { } value)
        {
            return "required";
        }

        if (value is < Min or > Max)
        {
            return "outOfRange";
        }

        return value * 100 % 1 != 0 ? "tooManyDecimals" : null;
    }
}
