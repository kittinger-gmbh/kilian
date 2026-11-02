using System.Globalization;

namespace Kilian.Api.Labels;

/// <summary>
/// The price line on a label (research R4): "€ " followed by a de-DE number with a thousands separator and two decimals, for example
/// "€ 9,90" or "€ 1.234,50". The number format is fixed here, so the culture of the server does not change the label. The frontend has
/// the same function (<c>formatLabelPrice</c>); both are tested with the same vectors.
/// </summary>
public static class LabelPrice
{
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
