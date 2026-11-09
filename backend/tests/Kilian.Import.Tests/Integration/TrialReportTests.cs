using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Report;
using Kilian.Import.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static Kilian.Import.Tests.Support.ImportHarness;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// The report of a trial and of an import (FR-019, FR-020, research R6, R11, R14; SC-005). A blocked run still builds the plan and the
/// movement grouping, so its report has the counts and the plan warnings. Needs <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class TrialReportTests
{
    /// <summary>
    /// The blocking codes of <see cref="EveryFindingCodeOnceBackupAsync"/>. <c>categoryNoName</c> and <c>movementUnknownArticle</c> are left
    /// out of this backup on purpose; <c>vendorFactorDiffers</c> is covered as the answer given in advance.
    /// </summary>
    private static readonly string[] BlockingCodes =
    [
        "articleNoVendor",
        "articleNoCategory",
        "articleNoName",
        "articleNoSellingPrice",
        "articleInParentCategory",
        "categoryUnknownAccount",
        "eanInvalid",
        "eanShared",
        "locationNameDuplicate",
        "valueOutOfRange",
    ];

    /// <summary>The warning codes of <see cref="EveryFindingCodeOnceBackupAsync"/>.</summary>
    private static readonly string[] WarningCodes =
    [
        "vendorMerged",
        "manufacturerNumberShared",
        "articlesMerged",
        "buyingPriceDerived",
        "textCleaned",
        "notImportedEmpty",
        "movementRowsSkipped",
        "negativeStock",
    ];

    [Fact]
    public async Task BlockedTrialListsEveryFindingCodeAndStillReportsTheNumbers()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await EveryFindingCodeOnceBackupAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        // No terminal: a blocked run must not ask, so a question would end the run with exit code 5 and fail the test.
        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Trial,
            answers: [new VendorFactorAnswer("Schaut", 2.0m)]);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Ergebnis: Blockiert: nichts geschrieben.", run.Report, StringComparison.Ordinal);

        var blocking = Section(run.Report, "Blockierend (");
        foreach (var code in BlockingCodes)
        {
            Assert.Contains(blocking, line => line.StartsWith($"[{code}] ", StringComparison.Ordinal));
        }

        var warnings = Section(run.Report, "Warnung (");
        foreach (var code in WarningCodes)
        {
            Assert.Contains(warnings, line => line.StartsWith($"[{code}] ", StringComparison.Ordinal));
        }

        var answers = Section(run.Report, "Fragen und Antworten");
        Assert.Contains(answers, line => line.StartsWith("[vendorFactorDiffers] ", StringComparison.Ordinal) && line.Contains("\"Schaut\" (2,0)", StringComparison.Ordinal));
        Assert.Contains(answers, line => line.Contains("vorgegeben (--vendor-factor)", StringComparison.Ordinal));

        var counts = Section(run.Report, "Zahlen");
        Assert.Contains(counts, line => line.StartsWith("Artikel ", StringComparison.Ordinal));
        Assert.Contains(counts, line => line.StartsWith("Lagerorte ", StringComparison.Ordinal));

        Assert.Contains(
            Section(run.Report, "Lagerbewegungen"),
            line => line.StartsWith("Lieferungen ", StringComparison.Ordinal) && line.Contains("Korrekturen (Altsystem) ", StringComparison.Ordinal));
        Assert.Contains(Section(run.Report, "Prüfung"), line => line == "nicht durchgeführt");
    }

    [Fact]
    public async Task BlockedRunWithAnOpenVendorQuestionNeverAsksAndDoesNotDeriveItsBuyingPrices()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Vendor(4, "Schaut", 2.0m)                              // the factor question of "Schaut" stays open
            .Article(301, "Ohne Einkaufspreis", 1, 2, null, 9m)     // its buying price would come from the selling price
            .Article(302, "Ohne Lieferant", null, 2, 5m, 9m);       // blocks the run
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);
        var asker = new CountingAsker();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, asker: asker);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Equal(0, asker.Asked);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains(
            Section(run.Report, "Fragen und Antworten"),
            line => line.StartsWith("[vendorFactorDiffers] ", StringComparison.Ordinal) && line.Contains("Offen:", StringComparison.Ordinal));
        Assert.Contains(
            Section(run.Report, "Warnung ("),
            line => line.StartsWith("[buyingPriceDerived] ", StringComparison.Ordinal) && line.Contains("wird nicht aus dem Verkaufspreis abgeleitet", StringComparison.Ordinal));
        Assert.Contains(Section(run.Report, "Zahlen"), line => line.StartsWith("Artikel ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CleanTrialReportsCountsAndStockOkAndLeavesTheTargetUnchanged()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Trial);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Ergebnis: Probelauf beendet (zurückgerollt)", run.Report, StringComparison.Ordinal);
        var verification = Section(run.Report, "Prüfung");
        Assert.Contains("Anzahl je Art: OK", verification);
        Assert.Contains("Bestand je Artikel und Lagerort: OK", verification);
        Assert.Contains(
            "Lieferungen 1 / Umlagerungen 1 / Korrekturen (Verkauf) 1 / Korrekturen (Altsystem) 0 / übersprungen 0",
            Section(run.Report, "Lagerbewegungen"));
    }

    [Fact]
    public async Task ImportOfTheSameBackupWritesDataAndASecondImportIsRefusedWithExitCode2()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var first = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Ok, first.Result.ExitCode);
        Assert.Contains("Ergebnis: Übernahme abgeschlossen", first.Report, StringComparison.Ordinal);
        await using (var context = target.CreateContext())
        {
            Assert.Equal(12, await context.Articles.CountAsync());
            Assert.Equal(3, await context.Vendors.CountAsync());
            Assert.True(await context.StockEntries.AnyAsync());
        }

        var second = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, stagingMustNotBeUsed: true);

        Assert.Equal(ExitCodes.Precondition, second.Result.ExitCode);
        Assert.Contains("Lieferanten", second.Report, StringComparison.Ordinal);
    }

    /// <summary>
    /// The Clean data plus one instance of every finding code the run reports, except the ones kept out of this backup (see
    /// <see cref="BlockingCodes"/>). Each row is named in the comment after it.
    /// </summary>
    private static async Task<LegacyDatabaseBuilder> EveryFindingCodeOnceBackupAsync()
    {
        var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Vendor(4, "Schaut", 2.0m)                                       // vendorFactorDiffers (answered in advance), vendorMerged
            .Vendor(9, "Faktor", 0.5m)                                       // valueOutOfRange: factor below 1.00
            .Article(201, "Ohne Lieferant", null, 2, 5m, 9m)                 // articleNoVendor
            .Article(202, "Ohne Kategorie", 1, null, 5m, 9m)                 // articleNoCategory
            .Article(203, "   ", 1, 2, 5m, 9m)                               // articleNoName
            .Article(204, "Ohne Verkaufspreis", 1, 2, 5m, 0m)                // articleNoSellingPrice
            .Article(205, "Im Oberordner", 1, 1, 5m, 9m)                     // articleInParentCategory (category 1 has sub-categories)
            .Category(20, "Ungültig", null, "4999")
            .Article(206, "Konto unbekannt", 1, 20, 5m, 9m)                  // categoryUnknownAccount
            .Article(207, "EAN falsch", 1, 2, 5m, 9m, "4012345678900")       // eanInvalid
            .Article(208, "EAN doppelt", 1, 2, 5m, 9m, "4012345678901", "X-208") // eanShared with article 1
            .Article(209, "Faktorartikel", 9, 2, 5m, 9m)                     // valueOutOfRange (the factor of vendor 9)
            .Article(210, "Steuer\u0007zeichen", 1, 2, 5m, 9m)               // textCleaned
            .Article(120, "Alt Name", 1, 2, 10m, 20m, "4012345678208", "504978", new DateTime(2019, 5, 1, 8, 0, 0))
            .Article(121, "Neu Name", 1, 2, 12m, 25m, "4012345678215", "504978", new DateTime(2021, 5, 1, 8, 0, 0)) // articlesMerged, manufacturerNumberShared
            .Location(50, "lager staw")                                      // locationNameDuplicate with "Lager STAW" (6)
            .Movement(90, 2, 1, 50, 1m, new DateTime(2020, 3, 6, 9, 0, 0))   // a delivery to the duplicate place
            .Movement(91, 2, 1, 2, 0m, new DateTime(2020, 3, 6, 10, 0, 0))   // movementRowsSkipped: amount 0
            .Movement(92, 2, 6, 4, 50m, new DateTime(2020, 3, 6, 11, 0, 0)); // negativeStock at "Lager STAW"
        return source;
    }

    /// <summary>The lines of one section of the report (after its header, up to the empty line that ends it).</summary>
    private static List<string> Section(string report, string title)
    {
        var lines = report.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var header = lines.FindIndex(line => line.StartsWith("== " + title, StringComparison.Ordinal));
        Assert.True(header >= 0, $"Der Bericht hat keinen Abschnitt \"{title}\".");
        var section = new List<string>();
        for (var index = header + 1; index < lines.Count && lines[index].Length > 0; index++)
        {
            section.Add(lines[index]);
        }

        return section;
    }

    /// <summary>Counts the questions and never gives an answer, so a question that is asked shows up in the test.</summary>
    private sealed class CountingAsker : IVendorFactorAsker
    {
        /// <summary>The number of questions asked.</summary>
        public int Asked { get; private set; }

        /// <inheritdoc />
        public decimal? Ask(string questionText, IReadOnlyList<decimal> choices)
        {
            Asked++;
            return null;
        }
    }
}
