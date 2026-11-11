using Kilian.Api.Data;
using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Report;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Tests.Support;

/// <summary>The outcome of one run of the pipeline in a test.</summary>
/// <param name="Result">The exit code and the report path.</param>
/// <param name="Report">The text of the report file.</param>
/// <param name="Console">Everything the run printed.</param>
public sealed record RunOutcome(ImportRunResult Result, string Report, string Console);

/// <summary>A temporary folder for the report; removed on dispose.</summary>
public sealed class TempFolder : IDisposable
{
    /// <summary>The folder path.</summary>
    public string Path { get; } = Directory.CreateTempSubdirectory("kilian-import-test-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>
/// Runs the import pipeline in tests against a target database, with the staging server of <c>KILIAN_TEST_SQL</c> instead of the
/// embedded one (research R15).
/// </summary>
public static class ImportHarness
{
    /// <summary>Runs a trial against a backup that must never be restored (the target refuses the run first).</summary>
    public static Task<RunOutcome> RunRefusedAsync(string target, TempFolder folder, bool clearTestData = false) =>
        RunAsync(target, "/var/opt/mssql/data/not-used.bak", folder, ImportMode.Trial, stagingMustNotBeUsed: true, clearTestData: clearTestData);

    /// <summary>Runs the pipeline and reads the report back.</summary>
    /// <param name="target">The target connection string.</param>
    /// <param name="backup">The backup path on the test server.</param>
    /// <param name="folder">Where the report goes.</param>
    /// <param name="mode">Trial or import.</param>
    /// <param name="afterPhase">The test hook (see <see cref="ImportRunSetup.AfterPhase"/>).</param>
    /// <param name="stagingMustNotBeUsed">Fails the test if the staging server is asked for.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <param name="answers">Pre-given vendor factor answers.</param>
    /// <param name="asker">The operator question; null means there is no terminal.</param>
    /// <param name="clearTestData">Runs with <c>--clear-test-data</c>.</param>
    /// <param name="skipBlockedArticles">Runs with <c>--skip-blocked-articles</c>.</param>
    /// <param name="afterRestore">The test hook that receives the name of the restored copy (see <see cref="ImportRunSetup.AfterRestore"/>).</param>
    public static async Task<RunOutcome> RunAsync(
        string target,
        string backup,
        TempFolder folder,
        ImportMode mode,
        Func<string, KilianDbContext?, Task>? afterPhase = null,
        bool stagingMustNotBeUsed = false,
        CancellationToken cancellationToken = default,
        IReadOnlyList<VendorFactorAnswer>? answers = null,
        IVendorFactorAsker? asker = null,
        Action<string>? afterRestore = null,
        bool clearTestData = false,
        bool skipBlockedArticles = false)
    {
        var console = new StringWriter();
        var reportPath = Path.Combine(folder.Path, "bericht.txt");
        var setup = new ImportRunSetup(
            new ImportRunOptions(mode, backup, reportPath, answers ?? [], clearTestData, skipBlockedArticles),
            _ => stagingMustNotBeUsed
                ? throw new InvalidOperationException("The staging server must not be needed for a refused run.")
                : Task.FromResult(TestSql.ServerConnectionString),
            target,
            console)
        {
            AfterPhase = afterPhase,
            AfterRestore = afterRestore,
            VendorFactorAsker = asker,
        };

        var result = await ImportRun.ExecuteAsync(setup, cancellationToken);
        return new RunOutcome(result, await File.ReadAllTextAsync(reportPath, CancellationToken.None), console.ToString());
    }

    /// <summary>The row count of every user table, by name.</summary>
    public static async Task<Dictionary<string, long>> RowCountsAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var list = new SqlCommand("SELECT [name] FROM sys.tables ORDER BY [name]", connection))
        await using (var reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var counts = new Dictionary<string, long>();
        foreach (var table in tables)
        {
            await using var count = new SqlCommand($"SELECT COUNT_BIG(*) FROM [{table}]", connection);
            counts[table] = Convert.ToInt64(await count.ExecuteScalarAsync());
        }

        return counts;
    }
}
