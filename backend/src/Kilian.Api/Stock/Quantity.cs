using System.Text.Json;

namespace Kilian.Api.Stock;

/// <summary>Which sign and zero rule a quantity must follow (data-model.md, Validation codes).</summary>
public enum QuantityRule
{
    /// <summary>A transfer count: greater than zero (<c>notPositive</c>).</summary>
    Positive,

    /// <summary>A delivery count: zero or more (<c>notPositive</c> below zero).</summary>
    NonNegative,

    /// <summary>A change that must not be zero: any non-zero signed value (<c>zero</c>).</summary>
    NonZero,

    /// <summary>
    /// A correction change in a draft: any signed value, zero included. A zero change may be saved and is refused when the movement is
    /// finalized (<c>zeroQuantity</c>), so the editor can hold a line the user is still typing.
    /// </summary>
    Signed,
}

/// <summary>The parsed value, or the error code of the first rule it breaks.</summary>
public readonly record struct QuantityResult(decimal? Value, string? Error);

/// <summary>
/// Quantities of stock movements (research R9, data-model.md): a JSON number with at most three decimals and an absolute
/// value of at most 99999.999. Decimals are allowed; the confirmation of a decimal value is a client concern.
/// </summary>
public static class Quantity
{
    public const decimal MaxAbsolute = 99999.999m;

    public static QuantityResult Parse(JsonElement element, QuantityRule rule)
    {
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDecimal(out var value))
        {
            return element.ValueKind == JsonValueKind.Number
                ? new QuantityResult(null, "outOfRange")
                : new QuantityResult(null, "invalidNumber");
        }

        if (decimal.Round(value, 3) != value)
        {
            return new QuantityResult(null, "tooManyDecimals");
        }

        if (Math.Abs(value) > MaxAbsolute)
        {
            return new QuantityResult(null, "outOfRange");
        }

        return rule switch
        {
            QuantityRule.Positive when value <= 0 => new QuantityResult(null, "notPositive"),
            QuantityRule.NonNegative when value < 0 => new QuantityResult(null, "notPositive"),
            QuantityRule.NonZero when value == 0 => new QuantityResult(null, "zero"),
            _ => new QuantityResult(value, null),
        };
    }

    /// <summary>True when the value has a fractional part (the client asks for a confirmation of such counts).</summary>
    public static bool HasDecimals(decimal value) => decimal.Truncate(value) != value;
}
