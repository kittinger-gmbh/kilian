using System.Globalization;
using System.Text;
using Kilian.Import.Checks;

namespace Kilian.Import.Report;

/// <summary>
/// Writes the import report as German plain text (UTF-8), sections in the order of contracts/cli.md. Empty sections print "keine".
/// </summary>
public static class ReportWriter
{
    private const string Keine = "keine";

    /// <summary>Renders the report.</summary>
    /// <param name="report">The report.</param>
    /// <returns>The text with <c>\n</c> line endings.</returns>
    public static string Render(ImportReport report)
    {
        var culture = ReportFormat.Culture;
        var lines = new List<string>
        {
            $"KILIAN Datenübernahme – {(report.Mode == ImportMode.Trial ? "Probelauf" : "Übernahme")}",
            $"Start: {report.Started.ToString("dd.MM.yyyy HH:mm:ss zzz", culture)}",
            $"Ende: {report.Finished.ToString("dd.MM.yyyy HH:mm:ss zzz", culture)}",
            $"Ergebnis: {report.Outcome}",
            $"Sicherung: {report.BackupFileName}",
            $"Ziel: {(report.Target is null ? "unbekannt" : $"{report.Target.Server} / {report.Target.Database}")}",
            string.Empty,
        };

        var blocking = report.Findings.Where(finding => finding.Severity == FindingSeverity.Blocking).ToList();
        var skipped = report.Findings.Where(finding => finding.Severity == FindingSeverity.Skipped).ToList();
        var answers = report.Findings.Where(finding => finding.Severity == FindingSeverity.Answer).ToList();
        var warnings = report.Findings.Where(finding => finding.Severity == FindingSeverity.Warning).ToList();

        if (report.ClearedTestData is not null)
        {
            AddSection(lines, "Vorhandene Testdaten im Ziel (--clear-test-data)", FormatCleared(report.ClearedTestData));
        }

        AddSection(lines, $"Blockierend ({blocking.Count})", blocking.Select(FormatFinding));
        if (skipped.Count > 0)
        {
            var articles = skipped.SelectMany(finding => finding.OldIds).Distinct().Count();
            AddSection(lines, $"Übersprungen (--skip-blocked-articles): {articles} Artikel, nicht übernommen", skipped.Select(FormatFinding));
        }

        AddSection(lines, "Fragen und Antworten", answers.Select(FormatFinding));
        AddSection(lines, $"Warnung ({warnings.Count})", warnings.Select(FormatFinding));
        AddSection(lines, "Zahlen", FormatCounts(report.Counts));
        AddSection(lines, "Lagerbewegungen", FormatMovements(report.Movements));
        AddSection(lines, "Prüfung", FormatVerification(report.Verification));

        return string.Join('\n', lines) + "\n";
    }

    /// <summary>Renders the report and writes it as UTF-8 without byte order mark.</summary>
    /// <param name="report">The report.</param>
    /// <param name="path">The file to write; an existing file is replaced.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public static Task WriteAsync(ImportReport report, string path, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(path, Render(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);

    private static void AddSection(List<string> lines, string title, IEnumerable<string> body)
    {
        lines.Add($"== {title} ==");
        var content = body.ToList();
        if (content.Count == 0)
        {
            lines.Add(Keine);
        }
        else
        {
            lines.AddRange(content);
        }

        lines.Add(string.Empty);
    }

    private static string FormatFinding(Finding finding)
    {
        var parts = new List<string>();
        if (finding.OldIds.Count > 0)
        {
            parts.Add($"Nr. {string.Join(", ", finding.OldIds)}");
        }

        if (finding.Name is not null)
        {
            parts.Add($"\"{finding.Name}\"");
        }

        if (finding.Value is not null)
        {
            parts.Add($"({finding.Value})");
        }

        var subject = parts.Count == 0 ? string.Empty : string.Join(' ', parts) + ": ";
        return $"[{finding.Code}] {subject}{finding.Message}";
    }

    private static IEnumerable<string> FormatCleared(ClearedTestData cleared)
    {
        if (cleared.Kinds.Count == 0)
        {
            yield return "Das Ziel enthielt keine Daten.";
            yield break;
        }

        yield return cleared.Committed
            ? "Gelöscht vor der Übernahme:"
            : "Nicht gelöscht (zurückgerollt); gelöscht worden wären:";
        foreach (var kind in cleared.Kinds)
        {
            yield return $"  {kind.Kind}: {ReportFormat.Count(kind.Count)}";
        }
    }

    private static IEnumerable<string> FormatCounts(IReadOnlyList<KindCount> counts)
    {
        if (counts.Count == 0)
        {
            yield break;
        }

        yield return $"{"Art",-18}{"gelesen",9}{"übernommen",13}{"zusammengeführt",17}{"nicht übernommen",19}";
        foreach (var count in counts)
        {
            yield return $"{count.Kind,-18}{ReportFormat.Count(count.Read),9}{ReportFormat.Count(count.Imported),13}"
                + $"{ReportFormat.Count(count.Merged),17}{ReportFormat.Count(count.NotImported),19}";
        }
    }

    private static IEnumerable<string> FormatMovements(MovementCounts? movements)
    {
        if (movements is null)
        {
            yield break;
        }

        yield return $"Lieferungen {ReportFormat.Count(movements.Deliveries)} / "
            + $"Umlagerungen {ReportFormat.Count(movements.Transfers)} / "
            + $"Korrekturen (Verkauf) {ReportFormat.Count(movements.SalesCorrections)} / "
            + $"Korrekturen (Altsystem) {ReportFormat.Count(movements.LegacyCorrections)} / "
            + $"übersprungen {ReportFormat.Count(movements.Skipped)}";
    }

    private static IEnumerable<string> FormatVerification(Verification? verification)
    {
        if (verification is null)
        {
            yield return "nicht durchgeführt";
            yield break;
        }

        yield return verification.CountDeviations.Count == 0
            ? "Anzahl je Art: OK"
            : "Anzahl je Art: Abweichungen";
        foreach (var deviation in verification.CountDeviations)
        {
            yield return $"  {deviation}";
        }

        yield return verification.StockDeviations.Count == 0
            ? "Bestand je Artikel und Lagerort: OK"
            : "Bestand je Artikel und Lagerort: Abweichungen";
        foreach (var deviation in verification.StockDeviations)
        {
            yield return $"  {deviation}";
        }
    }
}
