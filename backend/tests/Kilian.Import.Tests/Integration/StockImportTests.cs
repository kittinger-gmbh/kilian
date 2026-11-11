using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Kilian.Import.Cli;
using Kilian.Import.Report;
using Kilian.Import.Tests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static Kilian.Import.Tests.Support.ImportHarness;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// The stock import against a synthetic old database with one row of every movement class (FR-011a, FR-012 to FR-018, research R8, R10,
/// R12). Needs <c>KILIAN_TEST_SQL</c>. Task T046 writes the movements; these tests are the contract and stay red until then.
/// </summary>
public sealed class StockImportTests
{
    /// <summary>The name of the synthetic old user; it must never reach the target or the report (FR-018).</summary>
    private const string OldUser = "DOMAIN\\olduser";

    /// <summary>The old rows added to <see cref="LegacyDatabaseBuilder.Clean"/>: id, article, from, to, amount, time, comment; null user.</summary>
    private static readonly (int Id, int Article, int From, int To, decimal Amount, DateTime At, string? Comment)[] AddedRows =
    [
        // A delivery of two articles, one of them merged into article 1 (article 13 is older and shares its manufacturer number).
        (4, 1, 1, 4, 5m, Local(10, 9, 0), "Lieferung"),
        (5, 13, 1, 4, 3m, Local(10, 9, 0), "Lieferung"),
        (6, 2, 1, 4, 4m, Local(10, 9, 0), "Lieferung"),
        // Sales: a sale, and a negative sale (the same movement the other way round).
        (7, 1, 4, 2, 1m, Local(12, 15, 30), "Verkauf"),
        (8, 2, 4, 2, -2m, Local(13, 10, 0), "Verkauf"),
        // A transfer of a fractional amount.
        (9, 2, 4, 6, 0.5m, Local(14, 11, 0), "Umlagerung"),
        // Legacy corrections at one time: the lower old id is replayed first. Both are corrections with the place Korrektur or Einkauf.
        (10, 3, 3, 4, 2m, Local(15, 8, 0), "Inventur"),
        (11, 3, 4, 1, 1m, Local(15, 8, 0), "Inventur"),
        // Rows that are not carried over: between bookkeeping places and zero.
        (12, 1, 1, 2, 3m, Local(16, 9, 0), null),
        (13, 1, 4, 6, 0m, Local(16, 9, 0), null),
        // A gift box that ends at 0 for its only article, and a gift box that still holds goods.
        (14, 3, 1, 13, 2m, Local(16, 9, 0), "Kiste"),
        (15, 3, 13, 4, 2m, Local(17, 9, 0), "Umlagerung Kiste"),
        (16, 2, 1, 14, 4m, Local(18, 9, 0), "Kiste"),
    ];

    /// <summary>The Clean rows of <see cref="LegacyDatabaseBuilder.Clean"/> (for the expected stock): id, article, from, to, amount.</summary>
    private static readonly (int Id, int Article, int From, int To, decimal Amount)[] CleanRows =
    [
        (1, 1, 1, 4, 5m),
        (2, 1, 4, 2, 1m),
        (3, 2, 4, 6, 2.5m),
    ];

    /// <summary>The article of an old id after the merge: article 13 merged into article 1.</summary>
    private static readonly IReadOnlyDictionary<int, string> ArticleNames = new Dictionary<int, string>
    {
        [1] = "Sneaker Weiß",
        [2] = "Sneaker Schwarz",
        [3] = "Stiefel Braun",
    };

    /// <summary>The storage places of the scenario (bookkeeping places are not listed; Lager Grafenegg has no movement).</summary>
    private static readonly IReadOnlyDictionary<int, string> PlaceNames = new Dictionary<int, string>
    {
        [4] = "Geschäft STAW",
        [6] = "Lager STAW",
        [13] = "Weihnachten 2",
        [14] = "Kiste KIST-14",
    };

    /// <summary>The time as the old system stores it: Austrian local time in January (UTC+1).</summary>
    private static DateTime Local(int day, int hour, int minute) => new(2021, 1, day, hour, minute, 0);

    /// <summary>The same instant in UTC, as kilian stores it.</summary>
    private static DateTimeOffset Utc(int day, int hour, int minute) => new(2021, 1, day, hour - 1, minute, 0, TimeSpan.Zero);

    /// <summary>The synthetic old database: the Clean data, article 13 (merged into 1), place 14 (a box with a name from its barcode), and the added rows.</summary>
    private static async Task<LegacyDatabaseBuilder> ScenarioAsync()
    {
        var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean()
            .Article(13, "Sneaker Weiß alt", 1, 2, 40.00m, 79.90m, null, "A-100", new DateTime(2019, 6, 1))
            .Location(14, "", "KIST-14");
        foreach (var row in AddedRows)
        {
            source.Movement(row.Id, row.Article, row.From, row.To, row.Amount, row.At, row.Comment, OldUser);
        }

        // An amount NULL in the old system is skipped (research R8).
        source.Row(
            "stock",
            ("stockID", 17),
            ("articleID", 1),
            ("locationIn", 4),
            ("locationOut", 6),
            ("amount", null),
            ("timestamp", Local(19, 9, 0)),
            ("comment", null),
            ("usr", OldUser));
        return source;
    }

    /// <summary>The expected stock per (article name, place name): moved in minus moved out over all rows, bookkeeping places excluded.</summary>
    private static Dictionary<(string Article, string Place), decimal> ExpectedStock()
    {
        var rows = CleanRows.Select(row => (row.Article, row.From, row.To, row.Amount))
            .Concat(AddedRows.Select(row => (row.Article, row.From, row.To, row.Amount)));
        var stock = new Dictionary<(string Article, string Place), decimal>();
        foreach (var (article, from, to, amount) in rows)
        {
            var name = ArticleNames[article == 13 ? 1 : article];
            if (PlaceNames.TryGetValue(to, out var toName))
            {
                stock[(name, toName)] = stock.GetValueOrDefault((name, toName)) + amount;
            }

            if (PlaceNames.TryGetValue(from, out var fromName))
            {
                stock[(name, fromName)] = stock.GetValueOrDefault((name, fromName)) - amount;
            }
        }

        return stock.Where(pair => pair.Value != 0m).ToDictionary();
    }

    [Fact]
    public async Task StockPerArticleAndLocationEqualsTheOldStock()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);

        await using var context = target.CreateContext();
        var articles = await context.Articles.ToDictionaryAsync(article => article.Id, article => article.Name);
        var locations = await context.StockLocations.ToDictionaryAsync(location => location.Id, location => location.Name);
        var entries = await context.StockEntries.ToListAsync();
        var actual = entries
            .GroupBy(entry => (Article: articles[entry.ArticleId], Place: locations[entry.LocationId]))
            .ToDictionary(group => group.Key, group => group.Sum(entry => entry.Delta))
            .Where(pair => pair.Value != 0m)
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.Equal(ExpectedStock().OrderBy(pair => pair.Key), actual.OrderBy(pair => pair.Key));
    }

    [Fact]
    public async Task MovementsKeepTheirKindsQuantitiesAndBaseStock()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);

        await using var context = target.CreateContext();
        var shop = await context.StockLocations.SingleAsync(location => location.Name == "Geschäft STAW");
        var warehouse = await context.StockLocations.SingleAsync(location => location.Name == "Lager STAW");
        var vendor = await context.Vendors.SingleAsync(vendor => vendor.Name == "Schaut");
        var movements = await context.StockMovements.Include(movement => movement.Locations).Include(movement => movement.Lines)
            .ThenInclude(line => line.Counts).ToListAsync();

        // The delivery of 10 January: one vendor, one location, one count per line; article 13 is summed into article 1.
        var delivery = movements.Single(movement => movement.CreatedAt == Utc(10, 9, 0));
        Assert.Equal(MovementType.Delivery, delivery.Type);
        Assert.Equal(vendor.Id, delivery.VendorId);
        Assert.Equal(new[] { shop.Id }, delivery.Locations.Select(location => location.LocationId));
        Assert.Equal(2, delivery.Lines.Count);
        Assert.Equal(8m, delivery.Lines.Single(line => line.ArticleName == "Sneaker Weiß").Counts.Single().Quantity);
        Assert.Equal(4m, delivery.Lines.Single(line => line.ArticleName == "Sneaker Schwarz").Counts.Single().Quantity);

        // The transfer of 0.5 with a source and a destination.
        var transfer = movements.Single(movement => movement.Type == MovementType.Transfer && movement.Lines.Any(line => line.Quantity == 0.5m));
        Assert.Equal(shop.Id, transfer.SourceLocationId);
        Assert.Equal(warehouse.Id, transfer.DestinationLocationId);

        // Sales: the sale is -1 at the shop; the negative sale is +2. Base stock is the stock of the pair before the movement.
        var sale = movements.Single(movement => movement.CreatedAt == Utc(12, 15, 30));
        Assert.Equal(MovementType.Correction, sale.Type);
        Assert.Equal(MovementReason.SaleId, sale.ReasonId);
        var saleLine = Assert.Single(sale.Lines);
        Assert.Equal(-1m, saleLine.Quantity);
        Assert.Equal(shop.Id, saleLine.LocationId);
        Assert.Equal(EnteredAs.Change, saleLine.EnteredAs);
        Assert.Equal(12m, saleLine.BaseStock);

        var negativeSale = movements.Single(movement => movement.CreatedAt == Utc(13, 10, 0));
        Assert.Equal(MovementReason.SaleId, negativeSale.ReasonId);
        Assert.Equal(2m, Assert.Single(negativeSale.Lines).Quantity);
        Assert.Equal(1.5m, Assert.Single(negativeSale.Lines).BaseStock);

        // The legacy corrections: "Korrektur (Altsystem)", signed, replayed in old-id order at the same time.
        var legacyReason = await context.MovementReasons.SingleAsync(reason => reason.Name == "Korrektur (Altsystem)");
        var plus = movements.Single(movement => movement.CreatedAt == Utc(15, 8, 0) && movement.Lines.Any(line => line.Quantity == 2m));
        var minus = movements.Single(movement => movement.CreatedAt == Utc(15, 8, 0) && movement.Lines.Any(line => line.Quantity == -1m));
        Assert.Equal(legacyReason.Id, plus.ReasonId);
        Assert.Equal(legacyReason.Id, minus.ReasonId);
        Assert.Equal(0m, Assert.Single(plus.Lines).BaseStock);
        Assert.Equal(2m, Assert.Single(minus.Lines).BaseStock);
    }

    [Fact]
    public async Task EveryImportedMovementIsFinalizedAtItsOldTimeWithHistory()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);

        await using var context = target.CreateContext();
        var movements = await context.StockMovements.ToListAsync();
        Assert.NotEmpty(movements);
        Assert.All(movements, movement =>
        {
            Assert.Equal(MovementStatus.Finalized, movement.Status);
            Assert.Equal(movement.CreatedAt, movement.FinalizedAt);
            Assert.Equal(movement.CreatedAt, movement.EffectiveAt);
            Assert.Equal(ImportActor.Id, movement.CreatedById);
            Assert.Equal(ImportActor.Name, movement.CreatedByName);
            Assert.Equal(ImportActor.Name, movement.LastChangedByName);
            Assert.Equal(ImportActor.Name, movement.FinalizedByName);
        });
        Assert.Contains(movements, movement => movement.CreatedAt == Utc(10, 9, 0));

        // The ledger takes effect at the old time too, so the stock at a past moment (inventory cutoff) is right.
        var effective = movements.ToDictionary(movement => movement.Id, movement => movement.EffectiveAt);
        var ledger = await context.StockEntries.ToListAsync();
        Assert.NotEmpty(ledger);
        Assert.All(ledger, entry => Assert.Equal(effective[entry.MovementId], entry.EffectiveAt));

        var history = await context.HistoryEntries.Where(entry => entry.EntityType == HistoryEntityType.StockMovement).ToListAsync();
        Assert.Equal(movements.Count * 2, history.Count);
        foreach (var movement in movements)
        {
            var entries = history.Where(entry => entry.EntityId == movement.Id).ToList();
            Assert.Equal(new[] { HistoryEvent.Created, HistoryEvent.Finalized }, entries.Select(entry => entry.Event).Order());
            Assert.All(entries, entry =>
            {
                Assert.Equal(ImportActor.Id, entry.ActorId);
                Assert.Equal(ImportActor.Name, entry.ActorName);
                Assert.Equal(movement.CreatedAt, entry.OccurredAt);
            });
        }
    }

    [Fact]
    public async Task LegacyCorrectionReasonIsCreatedInactiveAndFreeOfFixedKind()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);

        await using var context = target.CreateContext();
        var reason = await context.MovementReasons.SingleAsync(reason => reason.Name == "Korrektur (Altsystem)");
        Assert.False(reason.IsActive);
        Assert.Null(reason.FixedKind);
        Assert.Equal(CorrectionDirection.Both, reason.CorrectionDirection);
    }

    [Fact]
    public async Task EmptyBoxIsInactiveAndTheUnusedPlaceIsAbsent()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);

        await using var context = target.CreateContext();
        var emptyBox = await context.StockLocations.SingleAsync(location => location.Name == "Weihnachten 2");
        Assert.False(emptyBox.IsActive);
        Assert.True((await context.StockLocations.SingleAsync(location => location.Name == "Kiste KIST-14")).IsActive);
        Assert.True((await context.StockLocations.SingleAsync(location => location.Name == "Geschäft STAW")).IsActive);
        Assert.False(await context.StockLocations.AnyAsync(location => location.Name == "Lager Grafenegg"));
    }

    [Fact]
    public async Task NoOldWindowsUserNameReachesTheTargetOrTheReport()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);
        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);

        foreach (var name in new[] { "olduser", "Chris" })
        {
            Assert.DoesNotContain(name, run.Report, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(name, run.Console, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(await FindTextAsync(target.ConnectionString, name));
        }
    }

    [Fact]
    public async Task StockRowOfAnUnknownArticleBlocksTheRunBeforeWriting()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        source.Movement(40, 777, 1, 4, 2m, Local(20, 9, 0), "Waise", OldUser);
        source.Movement(41, 777, 4, 6, 1m, Local(20, 9, 0), "Waise", OldUser);
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Import);

        Assert.Equal(ExitCodes.Blocked, run.Result.ExitCode);
        Assert.Contains("movementUnknownArticle", run.Report);
        Assert.Contains("777", run.Report);
        await using var context = target.CreateContext();
        Assert.Empty(await context.StockMovements.ToListAsync());
        Assert.Empty(await context.Articles.ToListAsync());
    }

    [Fact]
    public async Task WrongLedgerRowIsExitCode3ListedWithItsPairAndRolledBack()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await ScenarioAsync();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        var before = await RowCountsAsync(target.ConnectionString);
        string? injectedPair = null;

        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            afterPhase: async (phase, context) =>
            {
                if (phase != ImportPhases.Write)
                {
                    return;
                }

                // One extra ledger row on an existing (article, location) pair: that pair's stock is then one unit off the old rows.
                var entry = await context!.StockEntries.FirstAsync();
                var article = await context.Articles.SingleAsync(candidate => candidate.Id == entry.ArticleId);
                var location = await context.StockLocations.SingleAsync(candidate => candidate.Id == entry.LocationId);
                injectedPair = $"{article.Name} / {location.Name}";
                context.StockEntries.Add(new StockEntry
                {
                    MovementId = entry.MovementId,
                    ArticleId = entry.ArticleId,
                    LocationId = entry.LocationId,
                    Delta = 1m,
                });
                await context.SaveChangesAsync();
            });

        Assert.Equal(ExitCodes.Failure, run.Result.ExitCode);
        Assert.Contains("Fehlgeschlagen (zurückgerollt)", run.Report, StringComparison.Ordinal);
        Assert.Contains("Bestand je Artikel und Lagerort: Abweichungen", run.Report, StringComparison.Ordinal);
        Assert.NotNull(injectedPair);
        Assert.Contains($"  {injectedPair}: erwartet", run.Report, StringComparison.Ordinal);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
    }

    /// <summary>The text columns of every table of the target that contain the value, as "table.column" entries.</summary>
    private static async Task<List<string>> FindTextAsync(string connectionString, string value)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        var columns = new List<(string Table, string Column)>();
        await using (var list = new SqlCommand(
            """
            SELECT t.[name], c.[name] FROM sys.tables t
            JOIN sys.columns c ON c.[object_id] = t.[object_id]
            JOIN sys.types ty ON ty.[user_type_id] = c.[user_type_id]
            WHERE ty.[name] IN ('nvarchar', 'varchar', 'nchar', 'char', 'ntext', 'text')
            """,
            connection))
        await using (var reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var found = new List<string>();
        foreach (var (table, column) in columns)
        {
            await using var count = new SqlCommand($"SELECT COUNT_BIG(*) FROM [{table}] WHERE [{column}] LIKE @value", connection);
            count.Parameters.AddWithValue("@value", "%" + value + "%");
            if (Convert.ToInt64(await count.ExecuteScalarAsync()) > 0)
            {
                found.Add($"{table}.{column}");
            }
        }

        return found;
    }
}
