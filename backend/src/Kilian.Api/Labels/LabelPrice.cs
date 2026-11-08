using System.Globalization;

namespace Kilian.Api.Labels;

/// <summary>
/// The price line on a label (research R4): "€ " followed by a de-DE number with a thousands separator and two decimals, for example
/// "€ 9,90" or "€ 1.234,50". The number format is fixed here, so the culture of the server does not change the label. The frontend has
/// the same function (<c>formatLabelPrice</c>); both are tested with the same vectors.
/// </summary>
public static class LabelPrice
{
    /// <summary>The highest price a label can carry: "€ 9.999,99" is the widest line the price glyphs fit into the safe area.</summary>
    public const decimal Max = 9999.99m;

    private static readonly NumberFormatInfo DeDe = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberGroupSizes = [3],
        NumberDecimalDigits = 2,
        NegativeSign = "-",
    };

    public static string Format(decimal price) => "€ " + price.ToString("N2", DeDe);
}
