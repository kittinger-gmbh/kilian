using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.TaxRates;

/// <summary>Request body for creating a tax rate. Validation returns error codes, not prose.</summary>
public sealed record TaxRateInput(decimal? Percentage, string? RksvCategory = null)
{
    public const decimal Min = 0m;
    public const decimal Max = 100m;

    /// <summary>
    /// Reads <c>percentage</c> leniently: missing, <c>null</c> or a non-number counts as absent (code <c>required</c>). <c>rksvCategory</c>
    /// is read the same way (feature 012): a non-string counts as absent.
    /// </summary>
    public static TaxRateInput From(JsonElement root) =>
        new(JsonBody.GetDecimal(root, "percentage"), JsonBody.GetString(root, "rksvCategory"));

    /// <summary>
    /// Field name to error codes; empty when valid. At most one code per field: required, outOfRange, tooManyDecimals for the
    /// percentage; required (only when <paramref name="requireRksvCategory"/>, i.e. a register is in operation) or invalidValue for the
    /// category.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Validate(bool requireRksvCategory = false)
    {
        var errors = new Dictionary<string, string[]>();
        var code = ValidatePercentage(Percentage);
        if (code is not null)
        {
            errors["percentage"] = [code];
        }

        var categoryCode = ValidateRksvCategory(RksvCategory, requireRksvCategory);
        if (categoryCode is not null)
        {
            errors["rksvCategory"] = [categoryCode];
        }

        return errors;
    }

    private static string? ValidateRksvCategory(string? value, bool required)
    {
        if (value is null)
        {
            return required ? "required" : null;
        }

        return RksvCategories.Parse(value) is null ? "invalidValue" : null;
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

/// <summary>Request body of <c>PUT /api/tax-rates/{id}/rksv-category</c> (feature 012). A missing, <c>null</c> or non-string category counts as absent.</summary>
public sealed record RksvCategoryInput(string? RksvCategory = null)
{
    public static RksvCategoryInput From(JsonElement root) => new(JsonBody.GetString(root, "rksvCategory"));

    /// <summary>Error codes per field: <c>required</c> for an absent category once a register is in operation, <c>invalidValue</c> for an unknown value.</summary>
    public IReadOnlyDictionary<string, string[]> Validate(bool requireCategory)
    {
        if (RksvCategory is null)
        {
            return requireCategory ? new Dictionary<string, string[]> { ["rksvCategory"] = ["required"] } : new Dictionary<string, string[]>();
        }

        return RksvCategories.Parse(RksvCategory) is null
            ? new Dictionary<string, string[]> { ["rksvCategory"] = ["invalidValue"] }
            : new Dictionary<string, string[]>();
    }
}
