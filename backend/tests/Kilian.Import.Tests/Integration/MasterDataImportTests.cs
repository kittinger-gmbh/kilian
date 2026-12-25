using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.TaxRates;
using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Report;
using Kilian.Import.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static Kilian.Import.Tests.Support.ImportHarness;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// The master data import against the synthetic old database (FR-001 to FR-007a, FR-014, research R7, R9, R11). Needs
/// <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class MasterDataImportTests
{
    /// <summary>The articles of <see cref="LegacyDatabaseBuilder.Clean"/> as they must appear in the target.</summary>
    private static readonly (string Name, string Vendor, string Category, decimal Buying, decimal Selling, string? Manufacturer, string[] Eans)[] ExpectedArticles =
    [
        ("Sneaker Weiß", "Schaut", "Herren", 40.00m, 79.90m, "A-100", ["4012345678901"]),
        ("Sneaker Schwarz", "Schaut", "Herren", 40.00m, 79.90m, "A-101", ["4012345678024"]),
        ("Stiefel Braun", "Mayer", "Damen", 55.00m, 119.00m, null, ["0401234567800"]),
        ("Lederjacke Größe 42", "Mayer", "Damen", 124.50m, 249.00m, "B-200", ["4012345678048"]),
        ("Rucksack Klein", "Stolz", "Rucksäcke", 25.00m, 59.00m, "B-201", ["4012345678055"]),
        ("Tasche Leder", "Stolz", "Rucksäcke", 30.00m, 69.90m, "C-6", ["4012345678062"]),
        ("Tasche Canvas", "Stolz", "Rucksäcke", 20.00m, 49.90m, "C-7", ["4012345678079"]),
        ("Gürtel", "Mayer", "Herren", 12.00m, 29.90m, "D-8", []),
        ("Schuhpflege", "Stolz", "Herren", 4.50m, 9.90m, "D-9", ["4012345678093"]),
        ("Socken", "Stolz", "Herren", 3.00m, 6.90m, "E-10", ["4012345678109"]),
        ("Einlegesohle", "Schaut", "Herren", 6.00m, 14.90m, "E-11", ["4012345678116"]),
        ("Schnürsenkel", "Schaut", "Herren", 1.00m, 3.90m, "E-12", ["4012345678123"]),
    ];

    /// <summary>The blocking codes of <see cref="EveryBlockingKindStopsTheRunBeforeAnyWrite"/>, one instance each.</summary>
    private static readonly string[] BlockingCodes =
    [
        "articleNoVendor",
        "articleNoCategory",
        "articleNoName",
        "articleNoSellingPrice",
        "articleInParentCategory",
        "categoryUnknownAccount",
        "categoryNoName",
        "eanInvalid",
        "eanShared",
        "valueOutOfRange",
    ];

    [Fact]
    public async Task CleanBackupImportsEveryMasterDataRecordAsBuilt()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("Übernahme abgeschlossen", run.Report, StringComparison.Ordinal);
        Assert.Matches(@"\[4/8\] Prüfe die alten Daten … \(nach \d+:\d\d\)", run.Console);
        Assert.Contains("schreibe 12 Artikel", run.Console, StringComparison.Ordinal);
        Assert.Contains("[buyingPriceDerived]", run.Report, StringComparison.Ordinal);
        Assert.DoesNotContain("Chris", run.Report, StringComparison.Ordinal);

        await using var context = target.CreateContext();

        var rates = await context.TaxRates.OrderBy(rate => rate.Percentage).ToListAsync();
        Assert.Equal(new[] { 10m, 20m }, rates.Select(rate => rate.Percentage));
        Assert.All(rates, rate => Assert.True(rate.IsActive));

        var accounts = await context.ProceedsAccounts.Include(account => account.TaxRate).OrderBy(account => account.AccountNumber).ToListAsync();
        Assert.Equal(new short[] { 4000, 4001 }, accounts.Select(account => account.AccountNumber));
        Assert.Equal(new[] { "Erlöskonto 4000", "Erlöskonto 4001" }, accounts.Select(account => account.Name));
        Assert.Equal(new[] { 20m, 10m }, accounts.Select(account => account.TaxRate!.Percentage));
        Assert.All(accounts, account => Assert.True(account.IsActive));

        var vendors = await context.Vendors.ToListAsync();
        var vendorsByName = vendors.ToDictionary(vendor => vendor.Name);
        Assert.Equal(3, vendors.Count);
        Assert.Equal(2.0m, vendorsByName["Mayer"].CalculationFactor);
        Assert.Equal(2.5m, vendorsByName["Schaut"].CalculationFactor);
        Assert.Equal(3.0m, vendorsByName["Stolz"].CalculationFactor);
        Assert.All(vendors, vendor => Assert.True(vendor.IsActive));

        var categories = await context.Categories.Include(category => category.Parent).Include(category => category.ProceedsAccount)
            .Where(category => category.Id != Category.CommissionId)
            .OrderBy(category => category.Name).ToListAsync();
        Assert.True(await context.Categories.AnyAsync(category => category.Id == Category.CommissionId));
        Assert.Equal(
            new[] { "Damen", "Herren", "Rucksäcke", "Schuhe", "Taschen" },
            categories.Select(category => category.Name));
        Assert.Equal(new[] { "Schuhe", "Schuhe", "Taschen", null, null }, categories.Select(category => category.Parent?.Name));
        Assert.Equal(new short[] { 4000, 4000, 4001, 4000, 4001 }, categories.Select(category => category.ProceedsAccount!.AccountNumber));
        Assert.All(categories, category => Assert.True(category.IsActive));

        var articles = await context.Articles.Include(article => article.Vendor).Include(article => article.Category)
            .Include(article => article.Eans).ToListAsync();
        Assert.Equal(ExpectedArticles.Length, articles.Count);
        var articlesByName = articles.ToDictionary(article => article.Name);
        foreach (var expected in ExpectedArticles)
        {
            var article = articlesByName[expected.Name];
            Assert.Equal(expected.Vendor, article.Vendor!.Name);
            Assert.Equal(expected.Category, article.Category!.Name);
            Assert.Equal(expected.Buying, article.BuyingPrice);
            Assert.Equal(expected.Selling, article.SellingPrice);
            Assert.Equal(expected.Manufacturer, article.ManufacturerNumber);
            Assert.True(article.IsActive);
            Assert.Equal(expected.Eans.Order(), article.Eans.Select(ean => ean.Ean).Order());
            Assert.Equal(expected.Eans.Length > 0 ? 1 : 0, article.Eans.Count(ean => ean.IsMain));
        }

        Assert.Equal(11, await context.ArticleEans.CountAsync());

        // Master data only: locations, reasons and movements have their own history (StockImportTests).
        var history = await context.HistoryEntries
            .Where(entry => entry.ActorId == ImportActor.Id && entry.EntityType <= HistoryEntityType.Article).ToListAsync();
        Assert.Equal(2 + 2 + 3 + 5 + ExpectedArticles.Length, history.Count);
        Assert.All(history, entry =>
        {
            Assert.Equal(ImportActor.Name, entry.ActorName);
            Assert.Equal(HistoryEvent.Created, entry.Event);
        });
        Assert.Single(history.Select(entry => entry.OccurredAt).Distinct());
        Assert.Equal(2, history.Count(entry => entry.EntityType == HistoryEntityType.TaxRate));
        Assert.Equal(2, history.Count(entry => entry.EntityType == HistoryEntityType.ProceedsAccount));
        Assert.Equal(3, history.Count(entry => entry.EntityType == HistoryEntityType.Vendor));
        Assert.Equal(5, history.Count(entry => entry.EntityType == HistoryEntityType.Category));
        Assert.Equal(ExpectedArticles.Length, history.Count(entry => entry.EntityType == HistoryEntityType.Article));
        Assert.Equal(
            vendors.Select(vendor => vendor.Id).Order(),
            history.Where(entry => entry.EntityType == HistoryEntityType.Vendor).Select(entry => entry.EntityId).Order());
    }

    [Fact]
    public async Task SkipBlockedArticlesImportsTheRestAndListsTheSkippedOnes()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Article(107, "Ohne Preis", 1, 2, 5m, 0m)
            .Article(108, "EAN falsch", 1, 2, 5m, 9m, "4012345678900");
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var blocked = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, skipBlockedArticles: true);

        Assert.Equal(ExitCodes.Blocked, blocked.Result.ExitCode);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("2 Artikel mit blockierenden Befunden übersprungen", run.Report, StringComparison.Ordinal);
        Assert.Contains("== Blockierend (0) ==", run.Report, StringComparison.Ordinal);
        Assert.Contains("== Übersprungen (--skip-blocked-articles): 2 Artikel, nicht übernommen ==", run.Report, StringComparison.Ordinal);
        Assert.Contains("[articleNoSellingPrice] Nr. 107", run.Report, StringComparison.Ordinal);
        Assert.Contains("[eanInvalid] Nr. 108", run.Report, StringComparison.Ordinal);

        await using var context = target.CreateContext();
        var names = await context.Articles.Select(article => article.Name).ToListAsync();
        Assert.Equal(ExpectedArticles.Length, names.Count);
        Assert.DoesNotContain("Ohne Preis", names);
        Assert.DoesNotContain("EAN falsch", names);
    }

    [Fact]
    public async Task SkipBlockedArticlesStillStopsOnBlockingFindingsThatAreNotArticleFindings()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Vendor(9, "Faktor", 0.5m)
            .Article(103, "Faktorartikel", 9, 2, 5m, 9m)
            .Article(107, "Ohne Preis", 1, 2, 5m, 0m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, skipBlockedArticles: true);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Contains("[valueOutOfRange]", run.Report, StringComparison.Ordinal);
        Assert.Contains("[articleNoSellingPrice] Nr. 107", run.Report, StringComparison.Ordinal);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
    }

    [Fact]
    public async Task EveryBlockingKindStopsTheRunBeforeAnyWrite()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Vendor(9, "Faktor", 0.5m)
            .Category(20, "Ungültig", null, "4999")
            .Category(21, "Oberkat", null, "4000")
            .Category(22, "Unterkat", 21, "4000")
            .Article(101, "Konto unbekannt", 1, 20, 5m, 9m)
            .Article(102, "Im Oberordner", 1, 21, 5m, 9m)
            .Article(103, "Faktorartikel", 9, 2, 5m, 9m)
            .Article(104, "Ohne Lieferant", null, 2, 5m, 9m)
            .Article(105, "Ohne Kategorie", 1, null, 5m, 9m)
            .Article(106, "   ", 1, 2, 5m, 9m)
            .Article(107, "Ohne Preis", 1, 2, 5m, 0m)
            .Article(108, "EAN falsch", 1, 2, 5m, 9m, "4012345678900")
            .Article(109, "EAN doppelt", 1, 2, 5m, 9m, "4012345678901", "X-9")
            .Article(110, new string('N', 201), 1, 2, 5m, 9m)
            .Category(23, "   ", null, "4000")
            .Article(111, "Ohne Name", 1, 23, 5m, 9m)
            .Row("accounts", ("accountId", "4003"), ("taxRate", (object?)null))
            .Category(24, "Steuerlos", null, "4003")
            .Article(112, "Steuersatz fehlt", 1, 24, 5m, 9m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Blockiert: nichts geschrieben.", run.Report, StringComparison.Ordinal);
        Assert.Contains("Blockierend (", run.Report, StringComparison.Ordinal);
        foreach (var code in BlockingCodes)
        {
            Assert.Contains($"[{code}]", run.Report, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DifferingVendorFactorsWithAPreGivenAnswerMergeIntoOneVendor()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean().Vendor(4, "Schaut", 2.0m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            answers: [new VendorFactorAnswer("Schaut", 2.0m)]);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("[vendorMerged]", run.Report, StringComparison.Ordinal);
        Assert.Contains("vorgegeben (--vendor-factor)", run.Report, StringComparison.Ordinal);
        await using var context = target.CreateContext();
        var schaut = await context.Vendors.Where(vendor => vendor.Name == "Schaut").ToListAsync();
        var single = Assert.Single(schaut);
        Assert.Equal(2.0m, single.CalculationFactor);
        Assert.Equal(3, await context.Vendors.CountAsync());
    }

    [Fact]
    public async Task DifferingVendorFactorsWithoutAnAnswerStopWithExitCode5AndWriteNothing()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean().Vendor(4, "Schaut", 2.0m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Cancelled, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Abgebrochen", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefusedVendorFactorIsExitCode2AndAppearsAsBlockingFindingInTheReport()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean().Vendor(4, "Schaut", 2.0m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            answers: [new VendorFactorAnswer("Schaut", 4.0m)]);

        Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        var blocking = run.Report.IndexOf("== Blockierend", StringComparison.Ordinal);
        var refusal = run.Report.IndexOf("[vendorFactorDiffers]", StringComparison.Ordinal);
        var answers = run.Report.IndexOf("== Fragen und Antworten", StringComparison.Ordinal);
        Assert.True(blocking >= 0 && blocking < refusal && refusal < answers, run.Report);
        Assert.Contains("ist keiner der Faktoren", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CategoryWithArticlesAndAccountWithoutTaxRateBlocksTheRunAndItsArticlesAreNotDropped()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Row("accounts", ("accountId", "4003"), ("taxRate", (object?)null))
            .Category(24, "Steuerlos", null, "4003")
            .Article(112, "Steuersatz fehlt", 1, 24, 5m, 9m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("[categoryUnknownAccount] Nr. 24 \"Steuerlos\" (4003)", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BlockedRunNeverAsksTheVendorFactorQuestion()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean().Vendor(4, "Schaut", 2.0m).Article(104, "Ohne Lieferant", null, 2, 5m, 9m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var asker = new RecordingAsker(2.0m);

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, asker: asker);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Equal(0, asker.Asked);
    }

    [Fact]
    public async Task VendorFactorQuestionIsAskedOnlyAfterAllChecksAndThePlanUsesTheAnswer()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean().Vendor(4, "Schaut", 2.0m);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var asker = new RecordingAsker(2.0m);

        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            afterPhase: (phase, _) =>
            {
                asker.Phases.Add(phase);
                return Task.CompletedTask;
            },
            asker: asker);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Equal(new[] { true }, asker.AskedAfterChecks);
        Assert.Contains("gewählt", run.Report, StringComparison.Ordinal);
        await using var context = target.CreateContext();
        Assert.Equal(2.0m, Assert.Single(await context.Vendors.Where(vendor => vendor.Name == "Schaut").ToListAsync()).CalculationFactor);
    }

    [Fact]
    public async Task ArticlesSharingAManufacturerNumberBecomeOneWithTheNewerDataAndBothEans()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Article(120, "Alt Name", 1, 2, 10m, 20m, "4012345678208", "504978", new DateTime(2019, 5, 1, 8, 0, 0))
            .Article(121, "Neu Name", 1, 2, 12m, 25m, "4012345678215", "504978", new DateTime(2021, 5, 1, 8, 0, 0));
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("[articlesMerged]", run.Report, StringComparison.Ordinal);
        Assert.Contains("[manufacturerNumberShared]", run.Report, StringComparison.Ordinal);
        await using var context = target.CreateContext();
        var merged = await context.Articles.Include(article => article.Eans).Where(article => article.ManufacturerNumber == "504978").ToListAsync();
        var article = Assert.Single(merged);
        Assert.Equal("Neu Name", article.Name);
        Assert.Equal(12m, article.BuyingPrice);
        Assert.Equal(25m, article.SellingPrice);
        Assert.Equal(new[] { "4012345678208", "4012345678215" }, article.Eans.Select(ean => ean.Ean).Order());
        Assert.Equal("4012345678208", article.Eans.Single(ean => ean.IsMain).Ean);
        Assert.Equal(ExpectedArticles.Length + 1, await context.Articles.CountAsync());
    }

    [Fact]
    public async Task RecordsWithoutImportedUseAreNotImportedAndReported()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Vendor(4, "Leer", 2.0m)
            .Category(6, "Leer", null, "4000")
            .Account("4002", 2)
            .Category(7, "Leerkonto", null, "4002");
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("[notImportedEmpty] Nr. 4 \"Leer\"", run.Report, StringComparison.Ordinal);
        Assert.Contains("[notImportedEmpty] Nr. 6 \"Leer\"", run.Report, StringComparison.Ordinal);
        Assert.Contains("[notImportedEmpty] Nr. 7 \"Leerkonto\"", run.Report, StringComparison.Ordinal);
        Assert.Contains("[notImportedEmpty]", run.Report, StringComparison.Ordinal);
        Assert.Contains("(4002)", run.Report, StringComparison.Ordinal);

        await using var context = target.CreateContext();
        Assert.Equal(3, await context.Vendors.CountAsync());
        Assert.Equal(5, await context.Categories.CountAsync(category => category.Id != Category.CommissionId));
        Assert.False(await context.Vendors.AnyAsync(vendor => vendor.Name == "Leer"));
        Assert.False(await context.ProceedsAccounts.AnyAsync(account => account.AccountNumber == 4002));
        Assert.Equal(2, await context.TaxRates.CountAsync());
    }

    [Fact]
    public async Task IgnoredTablesWithRowsDoNotBreakTheImport()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Row("inventoryCorrection", ("inventoryID", 1))
            .Row("inventoryCorrection2", ("inventoryID", 2))
            .Row("stockTemp", ("stockID", 3))
            .Row("csv", ("line", "Chris;Lager;Test"));
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.DoesNotContain("Chris", run.Report, StringComparison.Ordinal);
        await using var context = target.CreateContext();
        Assert.Equal(ExpectedArticles.Length, await context.Articles.CountAsync());
    }

    [Fact]
    public async Task WrongCountInTheTargetIsExitCode3AndRollsBack()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            afterPhase: async (phase, context) =>
            {
                if (phase == ImportPhases.Write)
                {
                    context!.TaxRates.Add(new TaxRate { Percentage = 13m });
                    await context.SaveChangesAsync();
                }
            });

        Assert.Equal(ExitCodes.Failure, run.Result.ExitCode);
        Assert.Contains("Fehlgeschlagen (zurückgerollt)", run.Report, StringComparison.Ordinal);
        Assert.Contains("Anzahl je Art: Abweichungen", run.Report, StringComparison.Ordinal);
        Assert.Contains("Steuersätze: erwartet 2, im Ziel 3", run.Report, StringComparison.Ordinal);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
    }

    /// <summary>Answers with a fixed factor and records, for each question, whether the checks phase had already run.</summary>
    private sealed class RecordingAsker(decimal? answer) : IVendorFactorAsker
    {
        /// <summary>One entry per question asked: true when the checks phase had run before the question.</summary>
        public List<bool> AskedAfterChecks { get; } = [];

        /// <summary>The number of questions asked.</summary>
        public int Asked => AskedAfterChecks.Count;

        /// <summary>The phases seen so far; the recording test hook fills it.</summary>
        public List<string> Phases { get; } = [];

        /// <inheritdoc />
        public decimal? Ask(string questionText, IReadOnlyList<decimal> choices)
        {
            AskedAfterChecks.Add(Phases.Contains(ImportPhases.Checks));
            return answer;
        }
    }
}
