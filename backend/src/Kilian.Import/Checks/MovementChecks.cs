using System.Globalization;
using Kilian.Api.Stock;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Report;

namespace Kilian.Import.Checks;

/// <summary>
/// The quantity part of <c>valueOutOfRange</c> (data-model "Checks"): an old amount that kilian cannot store is blocking. Kilian keeps a
/// quantity with at most three decimals and an absolute value of at most <see cref="Quantity.MaxAbsolute"/> (the stock entries are
/// <c>decimal(8,3)</c>).
/// </summary>
public static class MovementChecks
{
    /// <summary>Adds one blocking <c>valueOutOfRange</c> finding per old movement row whose amount cannot be represented.</summary>
    /// <param name="rows">The old movement rows.</param>
    /// <param name="findings">Receives the findings.</param>
    public static void Run(IEnumerable<LegacyMovementRow> rows, Findings findings)
    {
        foreach (var row in rows)
        {
            if (row.Amount is not { } amount)
            {
                continue;
            }

            if (Math.Abs(amount) > Quantity.MaxAbsolute)
            {
                findings.Add(Out(row, amount, $"liegt außerhalb von ±{Quantity.MaxAbsolute.ToString("0.000", ReportFormat.Culture)}."));
            }
            else if (decimal.Round(amount, 3) != amount)
            {
                findings.Add(Out(row, amount, "hat mehr als drei Nachkommastellen."));
            }
        }
    }

    /// <summary>
    /// Adds one blocking <c>movementUnknownArticle</c> finding per article id that carried-over rows refer to although no such old article
    /// exists (an orphan row). Skipped rows are never written and are ignored here.
    /// </summary>
    /// <param name="rows">All classified movement rows.</param>
    /// <param name="articleOldIds">The old ids of all existing articles.</param>
    /// <param name="findings">Receives the findings.</param>
    public static void RunArticles(IEnumerable<MovementRowClass> rows, IReadOnlySet<int> articleOldIds, Findings findings)
    {
        var orphans = rows
            .Where(row => row.Kind != MovementRowKind.Skipped && !articleOldIds.Contains(row.Row.ArticleOldId))
            .GroupBy(row => row.Row.ArticleOldId)
            .OrderBy(group => group.Key);
        foreach (var group in orphans)
        {
            var ids = group.Select(row => row.Row.OldId).Order().ToList();
            findings.Add(new Finding(
                FindingSeverity.Blocking,
                "movementUnknownArticle",
                ids,
                null,
                group.Key.ToString(CultureInfo.InvariantCulture),
                $"Die Lagerbewegungen {string.Join(", ", ids)} gehören zum Artikel {group.Key}, den es im alten System nicht gibt."));
        }
    }

    private static Finding Out(LegacyMovementRow row, decimal amount, string reason) => new(
        FindingSeverity.Blocking,
        "valueOutOfRange",
        [row.OldId],
        null,
        amount.ToString("0.###############", CultureInfo.InvariantCulture),
        $"Feld \"Menge\" der Lagerbewegung {row.OldId} {reason}");
}
