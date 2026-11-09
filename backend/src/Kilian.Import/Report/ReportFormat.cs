using System.Globalization;

namespace Kilian.Import.Report;

/// <summary>German number formats for the report: decimal comma (<c>2,5</c>) and thousands point (<c>1.234</c>).</summary>
public static class ReportFormat
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Formats a decimal with one fraction digit, for example <c>2,5</c> or <c>3,0</c>.</summary>
    /// <param name="value">The value.</param>
    public static string Decimal(decimal value) => value.ToString("0.0", German);

    /// <summary>Formats a count with thousands points, for example <c>1.234</c>.</summary>
    /// <param name="value">The count.</param>
    public static string Count(int value) => value.ToString("N0", German);

    /// <summary>The German culture used for dates and numbers in the report.</summary>
    public static CultureInfo Culture => German;
}
