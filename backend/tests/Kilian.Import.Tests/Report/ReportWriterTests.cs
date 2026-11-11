using Kilian.Import.Checks;
using Kilian.Import.Report;

namespace Kilian.Import.Tests.Report;

/// <summary>The report layout of contracts/cli.md (R14).</summary>
public sealed class ReportWriterTests
{
    private static readonly DateTimeOffset Started = new(2026, 11, 9, 14, 30, 0, TimeSpan.FromHours(1));

    [Fact]
    public void SectionsAppearInContractOrder()
    {
        var output = ReportWriter.Render(FullReport());

        var order = new[]
        {
            "== Blockierend (1) ==",
            "== Fragen und Antworten ==",
            "== Warnung (1) ==",
            "== Zahlen ==",
            "== Lagerbewegungen ==",
            "== Prüfung ==",
        }.Select(header => output.IndexOf(header, StringComparison.Ordinal)).ToArray();

        Assert.All(order, index => Assert.True(index >= 0));
        Assert.Equal(order.OrderBy(index => index), order);
    }

    [Fact]
    public void FindingLineStartsWithItsCode()
    {
        var lines = ReportWriter.Render(FullReport()).Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Contains(lines, line => line.StartsWith("[articleNoVendor] ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("[vendorFactorDiffers] ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("[articlesMerged] ", StringComparison.Ordinal));
    }

    [Fact]
    public void FindingLineNamesOldIdsAndValue()
    {
        var output = ReportWriter.Render(FullReport());

        Assert.Contains("[articleNoVendor] Nr. 1234 \"Dekoherz gelb\" (4009079495324): kein Lieferant", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectionStringNeverAppearsInTheReport()
    {
        const string connectionString = "Server=tcp:kilian.database.windows.net;Database=kilian;User Id=importeur;Password=Geheim123!;";
        var report = FullReport() with { Target = ReportTarget.From(connectionString) };

        var output = ReportWriter.Render(report);

        Assert.DoesNotContain("Geheim123", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Server=", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(connectionString, output, StringComparison.Ordinal);
        Assert.Contains("Ziel: tcp:kilian.database.windows.net / kilian", output, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptySectionsPrintKeine()
    {
        var report = FullReport() with { Findings = [], Counts = [], Movements = null, Verification = null };

        var lines = ReportWriter.Render(report).Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Equal("== Blockierend (0) ==", lines[FindIndex(lines, "== Blockierend (0) ==")]);
        Assert.Equal("keine", lines[FindIndex(lines, "== Blockierend (0) ==") + 1]);
        Assert.Equal("keine", lines[FindIndex(lines, "== Fragen und Antworten ==") + 1]);
        Assert.Equal("keine", lines[FindIndex(lines, "== Zahlen ==") + 1]);
    }

    [Fact]
    public void NumbersUseGermanFormatting()
    {
        Assert.Equal("2,5", ReportFormat.Decimal(2.5m));
        Assert.Equal("3,0", ReportFormat.Decimal(3m));
        Assert.Equal("1.234", ReportFormat.Count(1234));
        Assert.Equal("118", ReportFormat.Count(118));

        var output = ReportWriter.Render(FullReport());

        Assert.Contains("Schaut\" (41) / \"schaut\" (97): Faktor 2,5 gewählt", output, StringComparison.Ordinal);
        Assert.Contains("1.234", output, StringComparison.Ordinal);
    }

    [Fact]
    public void HeaderNamesModeAndOutcome()
    {
        var output = ReportWriter.Render(FullReport());

        Assert.StartsWith("KILIAN Datenübernahme – Probelauf", output, StringComparison.Ordinal);
        Assert.Contains("Ergebnis: Probelauf zurückgerollt", output, StringComparison.Ordinal);
        Assert.Contains("Sicherung: KILIAN.bak", output, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutClearTestDataThereIsNoSection()
    {
        Assert.DoesNotContain("Testdaten", ReportWriter.Render(FullReport()), StringComparison.Ordinal);
    }

    [Fact]
    public void ClearedTestDataListsTheKindsWithCountsBeforeTheFindings()
    {
        var report = FullReport() with
        {
            ClearedTestData = new ClearedTestData([new ClearedKind("Artikel", 1234), new ClearedKind("Lieferanten", 3)], Committed: true),
        };

        var output = ReportWriter.Render(report);

        Assert.Contains("== Vorhandene Testdaten im Ziel (--clear-test-data) ==\nGelöscht vor der Übernahme:\n  Artikel: 1.234\n  Lieferanten: 3\n", output, StringComparison.Ordinal);
        Assert.True(
            output.IndexOf("Vorhandene Testdaten", StringComparison.Ordinal) < output.IndexOf("== Blockierend", StringComparison.Ordinal));
    }

    [Fact]
    public void ClearedTestDataThatWasRolledBackSaysSo()
    {
        var report = FullReport() with { ClearedTestData = new ClearedTestData([new ClearedKind("Artikel", 5)], Committed: false) };

        var output = ReportWriter.Render(report);

        Assert.Contains("Nicht gelöscht (zurückgerollt); gelöscht worden wären:\n  Artikel: 5\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearTestDataOnAnEmptyTargetSaysThereWasNothing()
    {
        var report = FullReport() with { ClearedTestData = new ClearedTestData([], Committed: true) };

        Assert.Contains("Das Ziel enthielt keine Daten.", ReportWriter.Render(report), StringComparison.Ordinal);
    }

    [Fact]
    public void SkippedArticlesGetTheirOwnSectionWithTheArticleCount()
    {
        var report = FullReport() with
        {
            Findings =
            [
                new Finding(FindingSeverity.Skipped, "eanInvalid", [322], "Teelicht", "2099999000276", "Prüfziffer", ArticleLevel: true),
                new Finding(FindingSeverity.Skipped, "articleNoSellingPrice", [322], "Teelicht", null, "Preis fehlt", ArticleLevel: true),
            ],
        };

        var output = ReportWriter.Render(report);

        Assert.Contains("== Übersprungen (--skip-blocked-articles): 1 Artikel, nicht übernommen ==", output, StringComparison.Ordinal);
        Assert.Contains("[eanInvalid] Nr. 322 \"Teelicht\" (2099999000276): Prüfziffer", output, StringComparison.Ordinal);
        Assert.Contains("== Blockierend (0) ==", output, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutSkippedFindingsThereIsNoSkippedSection()
    {
        Assert.DoesNotContain("Übersprungen", ReportWriter.Render(FullReport()), StringComparison.Ordinal);
    }

    private static int FindIndex(IReadOnlyList<string> lines, string text) =>
        lines.Select((line, index) => (line, index)).First(item => item.line == text).index;

    private static ImportReport FullReport() => new(
        Mode: ImportMode.Trial,
        Started: Started,
        Finished: Started.AddMinutes(12),
        Outcome: "Probelauf zurückgerollt",
        BackupFileName: "KILIAN.bak",
        Target: ReportTarget.From("Server=kilian-sql,1433;Database=kilian_test;User Id=sa;Password=Geheim123!"),
        Findings:
        [
            new Finding(FindingSeverity.Blocking, "articleNoVendor", [1234], "Dekoherz gelb", "4009079495324", "kein Lieferant"),
            new Finding(FindingSeverity.Answer, "vendorFactorDiffers", [41, 97], "Schaut", "2,5", "\"Schaut\" (41) / \"schaut\" (97): Faktor 2,5 gewählt"),
            new Finding(FindingSeverity.Warning, "articlesMerged", [3135, 3451], null, null, "3135, 3451 → 3451"),
        ],
        Counts:
        [
            new KindCount("Lieferanten", Read: 1234, Imported: 118, Merged: 2, NotImported: 0),
        ],
        Movements: new MovementCounts(Deliveries: 12, Transfers: 3, SalesCorrections: 4, LegacyCorrections: 0, Skipped: 2),
        Verification: new Verification(CountDeviations: [], StockDeviations: []));
}
