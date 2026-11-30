using System.Globalization;
using Kilian.Import.Report;

namespace Kilian.Import.Checks;

/// <summary>One vendor of a merge with differing factors, as shown in the question.</summary>
/// <param name="OldId">The old vendor id.</param>
/// <param name="Name">The vendor name as stored (cleaned).</param>
/// <param name="Factor">The vendor's factor; null when the old column is NULL.</param>
/// <param name="ArticleCount">The number of old articles of the vendor.</param>
public sealed record VendorQuestionEntry(int OldId, string Name, decimal? Factor, int ArticleCount);

/// <summary>Asks the operator which factor the merged vendor gets (contracts/cli.md, "Interaction").</summary>
public interface IVendorFactorAsker
{
    /// <summary>Shows the question and reads the choice.</summary>
    /// <param name="questionText">The full question text, ending with <c>Auswahl:</c>.</param>
    /// <param name="choices">The distinct factors; the operator picks one by its number.</param>
    /// <returns>The chosen factor, or null when no answer can be given (no terminal, end of input).</returns>
    decimal? Ask(string questionText, IReadOnlyList<decimal> choices);
}

/// <summary>The text of the vendor factor question in German, and the console implementation of <see cref="IVendorFactorAsker"/>.</summary>
public static class VendorFactorQuestion
{
    /// <summary>Formats a factor with a decimal comma and at least one decimal, for example <c>2,5</c> or <c>3,0</c>.</summary>
    /// <param name="factor">The factor; null is shown as <c>fehlt</c>.</param>
    /// <returns>The formatted factor.</returns>
    public static string FormatFactor(decimal? factor) =>
        factor is null ? "fehlt" : factor.Value.ToString("0.0#", ReportFormat.Culture);

    /// <summary>Builds the question text exactly as in contracts/cli.md.</summary>
    /// <param name="vendors">The vendors of the merge, in old-id order.</param>
    /// <param name="choices">The distinct factors, in the order they are numbered.</param>
    /// <returns>The lines of the question, separated by <c>\n</c>, the last one <c>Auswahl:</c>.</returns>
    public static string Text(IReadOnlyList<VendorQuestionEntry> vendors, IReadOnlyList<decimal> choices)
    {
        var described = string.Join(
            ", ",
            vendors.Select(vendor => $"\"{vendor.Name}\" (alt {vendor.OldId}, Faktor {FormatFactor(vendor.Factor)}, {vendor.ArticleCount} Artikel)"));

        var lines = new List<string>
        {
            $"Lieferanten werden zusammengeführt: {described}",
            "Welchen Kalkulationsfaktor soll der zusammengeführte Lieferant bekommen?",
        };
        for (var index = 0; index < choices.Count; index++)
        {
            lines.Add($"  {index + 1}) {FormatFactor(choices[index])}");
        }

        lines.Add("Auswahl:");
        return string.Join("\n", lines);
    }
}

/// <summary>
/// Asks on the console. Without a terminal (standard input redirected) it does not ask and returns null, so the run ends with exit
/// code 5 (contracts/cli.md).
/// </summary>
public sealed class ConsoleVendorFactorAsker : IVendorFactorAsker
{
    /// <inheritdoc />
    public decimal? Ask(string questionText, IReadOnlyList<decimal> choices)
    {
        if (Console.IsInputRedirected)
        {
            return null;
        }

        Console.Write(questionText + " ");
        while (true)
        {
            var line = Console.ReadLine();
            if (line is null)
            {
                return null;
            }

            if (int.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number >= 1
                && number <= choices.Count)
            {
                return choices[number - 1];
            }

            Console.Write("Bitte eine der Nummern aus der Liste eingeben: ");
        }
    }
}
