using Kilian.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Import.Target;

/// <summary>
/// The checks of the target before anything is restored or written (research R5). In this order: no pending migrations;
/// the login has the rights the import needs (FR-020a); the target is empty of the kinds listed in FR-019a. The first
/// failing group ends the check. With <c>--clear-test-data</c> the emptiness check is skipped (the data is deleted inside the
/// import transaction) and the login additionally needs SELECT and DELETE on every table that is cleared. Each refusal is a German message; an empty list means the target may be used.
/// Nothing is changed.
/// </summary>
public static class TargetPreconditions
{
    private const string MigrationsTable = "__EFMigrationsHistory";

    /// <summary>The tables the import writes: the login needs SELECT, INSERT and UPDATE on each.</summary>
    private static readonly string[] WrittenTables =
    [
        "TaxRates",
        "ProceedsAccounts",
        "Vendors",
        "Categories",
        "Articles",
        "ArticleEans",
        "StockLocations",
        "MovementReasons",
        "StockMovements",
        "StockMovementLocations",
        "StockMovementLines",
        "StockMovementLineCounts",
        "StockEntries",
        "HistoryEntries",
    ];

    /// <summary>
    /// The kinds that must be empty (FR-019a), each with a constant query (no table name is put into SQL text at run
    /// time). Movement reasons count only the custom ones and categories leave out the built-in "Kommissionsware"
    /// (<c>Category.CommissionId</c>): the four fixed reasons and that category are seeded by the migrations.
    /// </summary>
    private static readonly (string Kind, string Query)[] Kinds =
    [
        ("Steuersätze", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [TaxRates]) THEN 1 ELSE 0 END"),
        ("Erlöskonten", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [ProceedsAccounts]) THEN 1 ELSE 0 END"),
        ("Lieferanten", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [Vendors]) THEN 1 ELSE 0 END"),
        ("Kategorien", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [Categories] WHERE [Id] <> '00000000-0000-7000-8000-000000000101') THEN 1 ELSE 0 END"),
        ("Artikel", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [Articles]) THEN 1 ELSE 0 END"),
        ("Lagerorte", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [StockLocations]) THEN 1 ELSE 0 END"),
        ("Bewegungen", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [StockMovements]) THEN 1 ELSE 0 END"),
        ("Bewegungsgründe", "SELECT CASE WHEN EXISTS (SELECT 1 FROM [MovementReasons] WHERE [FixedKind] IS NULL) THEN 1 ELSE 0 END"),
    ];

    /// <summary>Runs the checks against the target.</summary>
    /// <param name="connectionString">The connection string of the target database.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <param name="configure">Configures every connection to the target (the Azure token callback); null for a local target.</param>
    /// <param name="clearTestData"><c>--clear-test-data</c>: the target may contain data, but the login needs DELETE rights.</param>
    /// <returns>The refusals in German; empty when the target may be used.</returns>
    public static async Task<IReadOnlyList<string>> CheckAsync(
        string connectionString,
        CancellationToken cancellationToken = default,
        Action<SqlConnection>? configure = null,
        bool clearTestData = false)
    {
        var pending = await PendingMigrationsAsync(connectionString, configure, cancellationToken);
        if (pending.Count > 0)
        {
            return
            [
                $"Ausstehende Migrationen: {string.Join(", ", pending)}. Starten Sie die App einmal gegen diese Datenbank, bevor Sie importieren.",
            ];
        }

        var missingRights = await MissingRightsAsync(connectionString, configure, clearTestData, cancellationToken);
        if (missingRights.Count > 0)
        {
            return [$"Dem Anmeldenamen fehlen Rechte: {string.Join(", ", missingRights)}."];
        }

        if (clearTestData)
        {
            return [];
        }

        var nonEmpty = await NonEmptyKindsAsync(connectionString, configure, cancellationToken);
        if (nonEmpty.Count > 0)
        {
            return
            [
                $"Das Ziel ist nicht leer; es enthält bereits: {string.Join(", ", nonEmpty)}. Der Import braucht eine leere Datenbank (FR-019a).",
            ];
        }

        return [];
    }

    private static async Task<IReadOnlyList<string>> PendingMigrationsAsync(
        string connectionString,
        Action<SqlConnection>? configure,
        CancellationToken cancellationToken)
    {
        await using var connection = TargetConnection.Create(connectionString, configure);
        var options = new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer(connection).Options;
        await using var context = new KilianDbContext(options);
        var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken);
        return pending.ToList();
    }

    private static async Task<List<string>> MissingRightsAsync(
        string connectionString,
        Action<SqlConnection>? configure,
        bool clearTestData,
        CancellationToken cancellationToken)
    {
        await using var connection = TargetConnection.Create(connectionString, configure);
        await connection.OpenAsync(cancellationToken);

        var missing = new List<string>();
        foreach (var table in WrittenTables)
        {
            foreach (var permission in new[] { "SELECT", "INSERT", "UPDATE" })
            {
                if (!await HasPermissionAsync(connection, table, permission, cancellationToken))
                {
                    missing.Add($"{permission} auf {table}");
                }
            }
        }

        if (clearTestData)
        {
            foreach (var table in TestDataCleaner.Tables)
            {
                foreach (var permission in new[] { "SELECT", "DELETE" })
                {
                    if (!await HasPermissionAsync(connection, table, permission, cancellationToken))
                    {
                        missing.Add($"{permission} auf {table}");
                    }
                }
            }
        }

        if (!await HasPermissionAsync(connection, MigrationsTable, "SELECT", cancellationToken))
        {
            missing.Add($"SELECT auf {MigrationsTable}");
        }

        return missing;
    }

    private static async Task<bool> HasPermissionAsync(
        SqlConnection connection,
        string table,
        string permission,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SELECT HAS_PERMS_BY_NAME(@object, N'OBJECT', @permission)", connection);
        command.Parameters.AddWithValue("@object", $"dbo.{table}");
        command.Parameters.AddWithValue("@permission", permission);

        // NULL when the object does not exist, which counts as missing.
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int granted && granted == 1;
    }

    private static async Task<List<string>> NonEmptyKindsAsync(string connectionString, Action<SqlConnection>? configure, CancellationToken cancellationToken)
    {
        await using var connection = TargetConnection.Create(connectionString, configure);
        await connection.OpenAsync(cancellationToken);

        var nonEmpty = new List<string>();
        foreach (var (kind, query) in Kinds)
        {
            await using var command = new SqlCommand(query, connection);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1)
            {
                nonEmpty.Add(kind);
            }
        }

        return nonEmpty;
    }
}
