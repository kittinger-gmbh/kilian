using Microsoft.Data.SqlClient;

namespace Kilian.Import.Tests.Support;

/// <summary>
/// Builds a synthetic database with the old kilian tables (data-model "Legacy schema read", old types) on the
/// <c>KILIAN_TEST_SQL</c> server and backs it up to a server-side file. Rows are queued by the fluent methods and
/// written by <see cref="BackupAsync"/>. The database is dropped on dispose and the backup file is deleted if the server allows it.
/// The data is invented: the real backup is never used in tests.
/// </summary>
public sealed class LegacyDatabaseBuilder : IAsyncDisposable
{
    /// <summary>The folder of the test server where backups are written (the default data folder of SQL Server).</summary>
    public const string ServerBackupFolder = "/var/opt/mssql/data";

    private const string Schema = """
        CREATE TABLE [taxRates] ([taxRateId] int NOT NULL PRIMARY KEY, [taxRate] int NOT NULL, [shoeppingKey] varchar(50) NULL);
        CREATE TABLE [accounts] ([accountId] char(4) NOT NULL PRIMARY KEY, [taxRate] int NULL);
        CREATE TABLE [vendor] ([vendorID] int NOT NULL PRIMARY KEY, [label] nvarchar(50) NULL, [calculation] decimal(3,1) NULL);
        CREATE TABLE [category] ([categoryID] int NOT NULL PRIMARY KEY, [parent] int NULL, [label] nvarchar(50) NULL, [account] char(4) NULL, [oldCatID] int NULL, [matchString] nvarchar(100) NULL);
        CREATE TABLE [article] ([articleID] int NOT NULL PRIMARY KEY, [ean] varchar(18) NULL, [manufArt] nvarchar(20) NULL, [label] nvarchar(255) NULL, [vendor] int NULL, [price_buy] decimal(6,2) NULL, [price_sell] decimal(6,2) NULL, [category] int NULL, [timestamp] datetime NOT NULL, [account] char(4) NULL, [comments] nvarchar(255) NULL, [oldID] int NULL, [picture] varbinary(max) NULL, [parent] int NULL, [isShoeppingProduct] bit NULL, [shoeppingUnit] nvarchar(20) NULL);
        CREATE TABLE [location] ([locationID] int NOT NULL PRIMARY KEY, [label] nvarchar(50) NULL, [barcode] varchar(50) NULL, [parent] int NULL);
        CREATE TABLE [stock] ([stockID] int NOT NULL PRIMARY KEY, [articleID] int NOT NULL, [locationIn] int NOT NULL, [locationOut] int NOT NULL, [amount] decimal(10,1) NULL, [timestamp] datetime NOT NULL, [comment] nvarchar(255) NULL, [usr] nvarchar(50) NULL);
        CREATE TABLE [inventory] ([inventoryID] int NOT NULL PRIMARY KEY, [articleID] int NOT NULL, [locationID] int NULL, [amount] decimal(10,1) NULL, [price] decimal(6,2) NULL, [timestamp] datetime NULL, [deviceID] int NULL, [calculation] decimal(3,1) NULL, [invYear] int NULL);
        CREATE TABLE [inventoryCorrection] ([inventoryID] int NULL);
        CREATE TABLE [inventoryCorrection2] ([inventoryID] int NULL);
        CREATE TABLE [stockTemp] ([stockID] int NULL);
        CREATE TABLE [csv] ([line] nvarchar(max) NULL);
        """;

    private static readonly DateTime DefaultTimestamp = new(2020, 1, 1, 8, 0, 0);

    private readonly HashSet<(string Table, string Column)> _omitted;
    private readonly List<(string Table, (string Column, object? Value)[] Values)> _rows = [];
    private string? _backupPath;
    private bool _disposed;

    private LegacyDatabaseBuilder(string name, string connectionString, IEnumerable<(string Table, string Column)> omitted)
    {
        DatabaseName = name;
        ConnectionString = connectionString;
        _omitted = [.. omitted];
    }

    /// <summary>The name of the source database on the test server.</summary>
    public string DatabaseName { get; }

    /// <summary>The connection string of the source database.</summary>
    public string ConnectionString { get; }

    /// <summary>
    /// Creates the source database with the old tables. Columns listed in <paramref name="omitColumns"/> are dropped from
    /// their tables, to build a backup that lacks them (FR-020). Rows never include an omitted column.
    /// </summary>
    /// <param name="omitColumns">Pairs of table and column to leave out, for example <c>("stock", "comment")</c>.</param>
    public static async Task<LegacyDatabaseBuilder> CreateAsync(params (string Table, string Column)[] omitColumns)
    {
        var name = TestSql.CreateName("legacy_source");
        await TestSql.ExecuteAsync($"CREATE DATABASE [{name}]");
        var connectionString = new SqlConnectionStringBuilder(TestSql.ServerConnectionString)
        {
            InitialCatalog = name,
        }.ConnectionString;
        var builder = new LegacyDatabaseBuilder(name, connectionString, omitColumns);
        try
        {
            await builder.CreateTablesAsync(omitColumns);
        }
        catch
        {
            await builder.DisposeAsync();
            throw;
        }

        return builder;
    }

    /// <summary>A tax rate (<c>taxRates</c>).</summary>
    public LegacyDatabaseBuilder TaxRate(int id, int percentage) =>
        Add("taxRates", ("taxRateId", id), ("taxRate", percentage));

    /// <summary>A proceeds account (<c>accounts</c>), with its tax rate.</summary>
    public LegacyDatabaseBuilder Account(string accountId, int taxRateId) =>
        Add("accounts", ("accountId", accountId), ("taxRate", taxRateId));

    /// <summary>A vendor (<c>vendor</c>) with its calculation factor.</summary>
    public LegacyDatabaseBuilder Vendor(int id, string label, decimal factor) =>
        Add("vendor", ("vendorID", id), ("label", label), ("calculation", factor));

    /// <summary>A category (<c>category</c>); <paramref name="account"/> is the four-character account number.</summary>
    public LegacyDatabaseBuilder Category(int id, string label, int? parent, string? account) =>
        Add("category", ("categoryID", id), ("parent", parent), ("label", label), ("account", account));

    /// <summary>An article (<c>article</c>).</summary>
    public LegacyDatabaseBuilder Article(
        int id,
        string label,
        int? vendor,
        int? category,
        decimal? buyingPrice,
        decimal? sellingPrice,
        string? ean = null,
        string? manufacturerNumber = null,
        DateTime? timestamp = null) =>
        Add(
            "article",
            ("articleID", id),
            ("ean", ean),
            ("manufArt", manufacturerNumber),
            ("label", label),
            ("vendor", vendor),
            ("price_buy", buyingPrice),
            ("price_sell", sellingPrice),
            ("category", category),
            ("timestamp", timestamp ?? DefaultTimestamp));

    /// <summary>A storage place or box (<c>location</c>).</summary>
    public LegacyDatabaseBuilder Location(int id, string? label, string? barcode = null) =>
        Add("location", ("locationID", id), ("label", label), ("barcode", barcode));

    /// <summary>A stock movement (<c>stock</c>): the article moves from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public LegacyDatabaseBuilder Movement(
        int id,
        int articleId,
        int from,
        int to,
        decimal amount,
        DateTime timestamp,
        string? comment = null,
        string? usr = null) =>
        Add(
            "stock",
            ("stockID", id),
            ("articleID", articleId),
            ("locationIn", to),
            ("locationOut", from),
            ("amount", amount),
            ("timestamp", timestamp),
            ("comment", comment),
            ("usr", usr));

    /// <summary>A raw row of any table, for example the tables the import ignores (FR-004).</summary>
    public LegacyDatabaseBuilder Row(string table, params (string Column, object? Value)[] values) => Add(table, values);

    /// <summary>A stocktake row (<c>inventory</c>). Only rows with a price above zero are read.</summary>
    public LegacyDatabaseBuilder Inventory(int id, int articleId, decimal? price, DateTime timestamp) =>
        Add(
            "inventory",
            ("inventoryID", id),
            ("articleID", articleId),
            ("price", price),
            ("timestamp", timestamp));

    /// <summary>
    /// A small, valid data set: four bookkeeping places, three storage places and one box with a barcode, two tax rates,
    /// two accounts, three vendors, two top-level categories with sub-categories, twelve articles, three movements and
    /// four stocktake rows (two of them priced above zero).
    /// </summary>
    public LegacyDatabaseBuilder Clean()
    {
        TaxRate(1, 20).TaxRate(2, 10);
        Account("4000", 1).Account("4001", 2);

        Vendor(1, "Schaut", 2.5m).Vendor(2, "Mayer", 2.0m).Vendor(3, "Stolz", 3.0m);

        Category(1, "Schuhe", null, "4000").Category(2, "Herren", 1, "4000").Category(3, "Damen", 1, "4000");
        Category(4, "Taschen", null, "4001").Category(5, "Rucksäcke", 4, "4001");

        Location(1, "Einkauf").Location(2, "Verkauf").Location(3, "Korrektur").Location(44, "Shöpping Verkauf");
        Location(4, "Geschäft STAW").Location(6, "Lager STAW").Location(8, "Lager Grafenegg");
        Location(13, "Weihnachten 2", "KIST-13");

        // Every EAN has a valid check digit; article 3 carries a 12-digit UPC-A (normalised with a leading 0), article 8 has none.
        Article(1, "Sneaker Weiß", 1, 2, 40.00m, 79.90m, "4012345678901", "A-100");
        Article(2, "Sneaker Schwarz", 1, 2, 40.00m, 79.90m, "4012345678024", "A-101");
        Article(3, "Stiefel Braun", 2, 3, 55.00m, 119.00m, "401234567800");
        Article(4, "Lederjacke Größe 42", 2, 3, null, 249.00m, "4012345678048", "B-200");
        Article(5, "Rucksack Klein", 3, 5, 25.00m, 59.00m, "4012345678055", "B-201");
        Article(6, "Tasche Leder", 3, 5, 30.00m, 69.90m, "4012345678062", "C-6");
        Article(7, "Tasche Canvas", 3, 5, 20.00m, 49.90m, "4012345678079", "C-7");
        Article(8, "Gürtel", 2, 2, 12.00m, 29.90m, null, "D-8");
        Article(9, "Schuhpflege", 3, 2, 4.50m, 9.90m, "4012345678093", "D-9");
        Article(10, "Socken", 3, 2, 3.00m, 6.90m, "4012345678109", "E-10");
        Article(11, "Einlegesohle", 1, 2, 6.00m, 14.90m, "4012345678116", "E-11");
        Article(12, "Schnürsenkel", 1, 2, 1.00m, 3.90m, "4012345678123", "E-12");

        var day = new DateTime(2020, 3, 2, 9, 0, 0);
        Movement(1, 1, 1, 4, 5.0m, day, "Wareneingang", "Chris");
        Movement(2, 1, 4, 2, 1.0m, new DateTime(2020, 3, 5, 15, 30, 0), null, "Chris");
        Movement(3, 2, 4, 6, 2.5m, new DateTime(2020, 4, 1, 12, 0, 0), "Umlagerung", null);

        var stocktake = new DateTime(2020, 6, 30, 10, 0, 0);
        Inventory(1, 1, 39.50m, stocktake);
        Inventory(2, 1, 0m, stocktake);
        Inventory(3, 2, 41.00m, stocktake);
        Inventory(4, 3, null, stocktake);

        return this;
    }

    /// <summary>Writes the queued rows and backs the database up to <c>/var/opt/mssql/data/&lt;name&gt;.bak</c> on the test server.</summary>
    /// <returns>The server-side path of the backup, for <c>RESTORE ... FROM DISK</c> on the same server.</returns>
    public async Task<string> BackupAsync()
    {
        await SaveAsync();
        var path = $"{ServerBackupFolder}/{DatabaseName}.bak";
        await TestSql.ExecuteAsync($"BACKUP DATABASE [{DatabaseName}] TO DISK = N'{path}' WITH INIT, FORMAT");
        _backupPath = path;
        return path;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await TestSql.DropDatabaseAsync(DatabaseName);
        if (_backupPath is not null)
        {
            await TestSql.TryDeleteFileAsync(_backupPath);
        }
    }

    private LegacyDatabaseBuilder Add(string table, params (string Column, object? Value)[] values)
    {
        _rows.Add((table, values.Where(value => !_omitted.Contains((table, value.Column))).ToArray()));
        return this;
    }

    private async Task CreateTablesAsync((string Table, string Column)[] omitColumns)
    {
        var script = Schema + string.Concat(omitColumns.Select(pair => $"\nALTER TABLE [{pair.Table}] DROP COLUMN [{pair.Column}];"));
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(script, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }

    private async Task SaveAsync()
    {
        if (_rows.Count == 0)
        {
            return;
        }

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction();
        foreach (var (table, values) in _rows)
        {
            var columns = string.Join(", ", values.Select(value => $"[{value.Column}]"));
            var parameters = string.Join(", ", values.Select((_, index) => $"@p{index}"));
            await using var command = new SqlCommand(
                $"INSERT INTO [{table}] ({columns}) VALUES ({parameters})",
                connection,
                transaction);
            for (var index = 0; index < values.Length; index++)
            {
                command.Parameters.Add(new SqlParameter($"@p{index}", values[index].Value ?? DBNull.Value));
            }

            await command.ExecuteNonQueryAsync();
        }

        transaction.Commit();
        _rows.Clear();
    }
}
