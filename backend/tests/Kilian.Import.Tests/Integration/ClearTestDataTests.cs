using System.Security.Cryptography;
using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.Inventory;
using Kilian.Api.Labels;
using Kilian.Api.MovementReasons;
using Kilian.Api.Vendors;
using Kilian.Import.Cli;
using Kilian.Import.Report;
using Kilian.Import.Target;
using Kilian.Import.Tests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static Kilian.Import.Tests.Support.ImportHarness;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// <c>--clear-test-data</c> (FR-019a replacement): the existing data is deleted inside the write transaction, the migration history
/// and the fixed movement reasons stay, a trial rolls the deletion back. Needs <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class ClearTestDataTests
{
    /// <summary>
    /// Fills the target with an earlier import of the clean backup and adds what an import does not create: a custom movement reason,
    /// an open and a booked inventory (the booked one points at a movement that points back at it), and a label print job.
    /// </summary>
    private static async Task SeedOldDataAsync(TargetDatabase target, string backup)
    {
        using var folder = new TempFolder();
        var first = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, first.Result.ExitCode);

        await using var context = target.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var locationId = (await context.StockLocations.OrderBy(location => location.Name).FirstAsync()).Id;
        var articleId = (await context.Articles.FirstAsync()).Id;
        var movement = await context.StockMovements.FirstAsync();

        context.MovementReasons.Add(new MovementReason { Name = "Eigener Testgrund", FixedKind = null });
        context.Vendors.Add(new Vendor { Name = "Altlast", CalculationFactor = 1.5m });

        var booked = new InventoryRun
        {
            LocationId = locationId,
            InventoryDate = DateOnly.FromDateTime(DateTime.Today),
            CutoffAt = now,
            Status = InventoryStatus.Booked,
            MovementId = movement.Id,
            BookedAt = now,
            BookedByName = "Test",
            CreatedAt = now,
            CreatedById = "t",
            CreatedByName = "Test",
            LastChangedAt = now,
            LastChangedById = "t",
            LastChangedByName = "Test",
        };
        var open = new InventoryRun
        {
            LocationId = locationId,
            InventoryDate = DateOnly.FromDateTime(DateTime.Today),
            CutoffAt = now,
            Status = InventoryStatus.Open,
            CreatedAt = now,
            CreatedById = "t",
            CreatedByName = "Test",
            LastChangedAt = now,
            LastChangedById = "t",
            LastChangedByName = "Test",
        };
        context.InventoryRuns.AddRange(booked, open);
        context.InventoryEntries.Add(new InventoryEntry
        {
            Id = Guid.CreateVersion7(),
            RunId = open.Id,
            ArticleId = articleId,
            Quantity = 2m,
            Valuation = 3m,
            CreatedAt = now,
            CreatedById = "t",
            CreatedByName = "Test",
            LastChangedAt = now,
            LastChangedById = "t",
            LastChangedByName = "Test",
        });
        context.PrintJobs.Add(new PrintJob
        {
            Id = Guid.CreateVersion7(),
            CreatedAt = now,
            ActorId = "t",
            Items = "[]",
            ItemsHash = SHA256.HashData([1]),
            ArticleCount = 1,
            LabelCount = 1,
        });
        await context.SaveChangesAsync();

        // The movement points back at the inventory it was booked by.
        movement.InventoryRunId = booked.Id;
        await context.SaveChangesAsync();
    }

    private static async Task<(HashSet<Guid> Articles, HashSet<Guid> Vendors, HashSet<Guid> Movements)> IdsAsync(TargetDatabase target)
    {
        await using var context = target.CreateContext();
        return (
            (await context.Articles.Select(article => article.Id).ToListAsync()).ToHashSet(),
            (await context.Vendors.Select(vendor => vendor.Id).ToListAsync()).ToHashSet(),
            (await context.StockMovements.Select(movement => movement.Id).ToListAsync()).ToHashSet());
    }

    [Fact]
    public async Task NonEmptyTargetWithTheFlagImportsAndTheOldRowsAreGone()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        await SeedOldDataAsync(target, backup);
        var old = await IdsAsync(target);
        var fixedReasons = await RowCountsFixedAsync(target);
        Assert.True(fixedReasons > 0);
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, clearTestData: true);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("Übernahme abgeschlossen", run.Report, StringComparison.Ordinal);
        Assert.Contains("ACHTUNG: --clear-test-data löscht alle vorhandenen Daten im Ziel:", run.Console, StringComparison.Ordinal);
        Assert.Contains("Artikel 12", run.Console, StringComparison.Ordinal);
        Assert.Contains("Lieferanten 4", run.Console, StringComparison.Ordinal);
        Assert.Contains("Inventuren 2", run.Console, StringComparison.Ordinal);
        Assert.Contains("Etikettendrucke 1", run.Console, StringComparison.Ordinal);
        Assert.Contains("Bewegungsgründe (eigene) 1", run.Console, StringComparison.Ordinal);
        Assert.Contains("== Vorhandene Testdaten im Ziel (--clear-test-data) ==", run.Report, StringComparison.Ordinal);
        Assert.Contains("Gelöscht vor der Übernahme:", run.Report, StringComparison.Ordinal);
        Assert.Contains("  Artikel: 12", run.Report, StringComparison.Ordinal);

        var now = await IdsAsync(target);
        Assert.Equal(12, now.Articles.Count);
        Assert.Empty(now.Articles.Intersect(old.Articles));
        Assert.Empty(now.Vendors.Intersect(old.Vendors));
        Assert.Empty(now.Movements.Intersect(old.Movements));

        await using var context = target.CreateContext();
        Assert.False(await context.Vendors.AnyAsync(vendor => vendor.Name == "Altlast"));
        Assert.False(await context.MovementReasons.AnyAsync(reason => reason.Name == "Eigener Testgrund"));
        Assert.Empty(await context.InventoryRuns.ToListAsync());
        Assert.Empty(await context.InventoryEntries.ToListAsync());
        Assert.Empty(await context.PrintJobs.ToListAsync());

        // The fixed reasons stay (the import itself adds the custom reason of the old system), and so does the migration history.
        Assert.Equal(fixedReasons, await RowCountsFixedAsync(target));
        Assert.Equal(fixedReasons, await context.HistoryEntries.LongCountAsync(entry => entry.EntityType == HistoryEntityType.MovementReason && entry.ActorId == "system"));
        Assert.Equal(context.Database.GetMigrations().Count(), (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public async Task ClearingTestDataKeepsTheBuiltInCommissionCategoryAndItsHistory()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        await SeedOldDataAsync(target, backup);
        await using (var context = target.CreateContext())
        {
            // A commission subcategory is test data like any other category, although its parent stays.
            var accountId = (await context.ProceedsAccounts.FirstAsync()).Id;
            context.Categories.Add(new Category { Name = "Mode Muster", ParentId = Category.CommissionId, ProceedsAccountId = accountId });
            await context.SaveChangesAsync();
        }

        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, clearTestData: true);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        // Five imported categories and the subcategory; the built-in one is neither counted nor deleted.
        Assert.Contains("Kategorien 6", run.Console, StringComparison.Ordinal);
        await using var after = target.CreateContext();
        var builtIn = await after.Categories.SingleAsync(category => category.Id == Category.CommissionId);
        Assert.Equal(Category.CommissionName, builtIn.Name);
        Assert.False(await after.Categories.AnyAsync(category => category.Name == "Mode Muster"));
        var history = await after.HistoryEntries
            .SingleAsync(entry => entry.EntityType == HistoryEntityType.Category && entry.EntityId == Category.CommissionId);
        Assert.Equal(HistoryEvent.Created, history.Event);
        Assert.Equal("system", history.ActorId);
    }

    [Fact]
    public async Task TrialWithTheFlagLeavesTheOldDataIntact()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        await SeedOldDataAsync(target, backup);
        var before = await RowCountsAsync(target.ConnectionString);
        var oldIds = await IdsAsync(target);
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Trial, clearTestData: true);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("Probelauf beendet (zurückgerollt)", run.Report, StringComparison.Ordinal);
        Assert.Contains("ACHTUNG: --clear-test-data", run.Console, StringComparison.Ordinal);
        Assert.Contains("Im Probelauf wird das zurückgerollt.", run.Console, StringComparison.Ordinal);
        Assert.Contains("Nicht gelöscht (zurückgerollt)", run.Report, StringComparison.Ordinal);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Equal(oldIds.Articles, (await IdsAsync(target)).Articles);
    }

    [Fact]
    public async Task WithoutTheFlagANonEmptyTargetIsStillRefused()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        await SeedOldDataAsync(target, backup);
        var before = await RowCountsAsync(target.ConnectionString);
        using var folder = new TempFolder();

        var run = await RunRefusedAsync(target.ConnectionString, folder);

        Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
        Assert.Contains("Das Ziel ist nicht leer", run.Report, StringComparison.Ordinal);
        Assert.DoesNotContain("Testdaten", run.Report, StringComparison.Ordinal);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
    }

    [Fact]
    public async Task TheFlagOnAnEmptyTargetImportsAndReportsNothingToDelete()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import, clearTestData: true);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Contains("Das Ziel enthält keine Daten.", run.Console, StringComparison.Ordinal);
        Assert.Contains("Das Ziel enthielt keine Daten.", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFlagStillRefusesPendingMigrations()
    {
        await using var target = await TargetDatabase.CreateUnmigratedAsync();
        using var folder = new TempFolder();

        var run = await RunRefusedAsync(target.ConnectionString, folder, clearTestData: true);

        Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
        Assert.Contains("Ausstehende Migrationen", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFlagNeedsDeleteRights()
    {
        await using var target = await TargetDatabase.CreateAsync();
        var login = TestSql.CreateName("kilian_nodelete");
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)) + "aA1!";
        await TestSql.ExecuteAsync($"CREATE LOGIN [{login}] WITH PASSWORD = N'{password}', CHECK_POLICY = OFF");
        try
        {
            await using (var connection = new SqlConnection(target.ConnectionString))
            {
                await connection.OpenAsync();
                await using var command = new SqlCommand(
                    $"CREATE USER [{login}] FOR LOGIN [{login}]; GRANT SELECT, INSERT, UPDATE ON SCHEMA::dbo TO [{login}];",
                    connection);
                await command.ExecuteNonQueryAsync();
            }

            var noDelete = new SqlConnectionStringBuilder(target.ConnectionString) { UserID = login, Password = password }.ConnectionString;
            using var folder = new TempFolder();

            var withFlag = await RunRefusedAsync(noDelete, folder, clearTestData: true);
            var withoutFlag = await TargetPreconditions.CheckAsync(noDelete);

            Assert.Equal(ExitCodes.Precondition, withFlag.Result.ExitCode);
            Assert.Contains("DELETE auf Articles", withFlag.Report, StringComparison.Ordinal);
            Assert.DoesNotContain(password, withFlag.Report + withFlag.Console, StringComparison.Ordinal);
            Assert.Empty(withoutFlag);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestSql.ExecuteAsync($"DROP LOGIN [{login}]");
        }
    }

    [Fact]
    public async Task TheCleanerCoversEveryTableOfTheModel()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var context = target.CreateContext();

        // Entities without a table (the indexed view ArticleLocationStock) are kept by SQL Server and need no cleaning.
        var tables = context.Model.GetEntityTypes().Select(type => type.GetTableName()).OfType<string>().ToHashSet();

        Assert.Equal(tables.OrderBy(name => name), TestDataCleaner.Tables.OrderBy(name => name));
    }

    private static async Task<long> RowCountsFixedAsync(TargetDatabase target)
    {
        await using var context = target.CreateContext();
        return await context.MovementReasons.LongCountAsync(reason => reason.FixedKind != null);
    }
}
