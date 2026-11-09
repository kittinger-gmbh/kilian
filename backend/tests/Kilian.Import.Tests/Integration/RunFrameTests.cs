using System.Security.Cryptography;
using Kilian.Api.Data;
using Kilian.Api.MovementReasons;
using Kilian.Api.TaxRates;
using Kilian.Api.Vendors;
using Kilian.Import.Cli;
using Kilian.Import.Report;
using Kilian.Import.Tests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Import.Tests.Support.ImportHarness;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// The frame of a run (research R4, R5): refusals of the target, the trial leaving the target untouched (SC-005) and the
/// rollback of everything when a phase fails. Needs <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class RunFrameTests
{
    [Fact]
    public async Task PendingMigrationsAreRefusedWithExitCode2()
    {
        await using var target = await TargetDatabase.CreateUnmigratedAsync();
        using var folder = new TempFolder();

        var run = await RunRefusedAsync(target.ConnectionString, folder);

        Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
        Assert.Contains("Ausstehende Migrationen", run.Report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("vendor", "Lieferanten")]
    [InlineData("taxRate", "Steuersätze")]
    [InlineData("customReason", "Bewegungsgründe")]
    public async Task TargetWithRecordsIsRefusedNamingTheKind(string seed, string kind)
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using (var context = target.CreateContext())
        {
            switch (seed)
            {
                case "vendor":
                    context.Vendors.Add(new Vendor { Name = "Schaut", CalculationFactor = 2.5m });
                    break;
                case "taxRate":
                    context.TaxRates.Add(new TaxRate { Percentage = 20m });
                    break;
                default:
                    context.MovementReasons.Add(new MovementReason { Name = "Korrektur (Altsystem)", FixedKind = null });
                    break;
            }

            await context.SaveChangesAsync();
        }

        using var folder = new TempFolder();
        var run = await RunRefusedAsync(target.ConnectionString, folder);

        Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
        Assert.Contains(kind, run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyTheFixedMovementReasonsAreNotContent()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Trial);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
    }

    [Fact]
    public async Task LoginWithoutInsertOnArticlesIsRefusedNamingThePermission()
    {
        await using var target = await TargetDatabase.CreateAsync();
        var login = TestSql.CreateName("kilian_ro");
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)) + "aA1!";
        await TestSql.ExecuteAsync($"CREATE LOGIN [{login}] WITH PASSWORD = N'{password}', CHECK_POLICY = OFF");
        try
        {
            await using (var connection = new SqlConnection(target.ConnectionString))
            {
                await connection.OpenAsync();
                await using var command = new SqlCommand(
                    $"CREATE USER [{login}] FOR LOGIN [{login}]; GRANT SELECT ON SCHEMA::dbo TO [{login}];",
                    connection);
                await command.ExecuteNonQueryAsync();
            }

            var readOnly = new SqlConnectionStringBuilder(target.ConnectionString)
            {
                UserID = login,
                Password = password,
            }.ConnectionString;
            using var folder = new TempFolder();

            var run = await RunRefusedAsync(readOnly, folder);

            Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
            Assert.Contains("INSERT auf Articles", run.Report, StringComparison.Ordinal);
            Assert.DoesNotContain(password, run.Report + run.Console, StringComparison.Ordinal);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestSql.ExecuteAsync($"DROP LOGIN [{login}]");
        }
    }

    [Fact]
    public async Task TrialOfTheCleanBackupLeavesEveryTableUnchanged()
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
        Assert.Contains("Probelauf beendet (zurückgerollt)", run.Report, StringComparison.Ordinal);
        Assert.False(run.Console.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TrialRollsBackWhatWasWritten()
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
            ImportMode.Trial,
            afterPhase: AddReasonAfterWriteAsync);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
    }

    [Fact]
    public async Task ImportCommitsWhatWasWritten()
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
            afterPhase: AddReasonAfterWriteAsync);

        Assert.Equal(ExitCodes.Ok, run.Result.ExitCode);
        var after = await RowCountsAsync(target.ConnectionString);
        Assert.Equal(before["MovementReasons"] + 1, after["MovementReasons"]);
        Assert.Equal(2, after["TaxRates"]);
    }

    [Fact]
    public async Task ExceptionAfterTheFirstWriteRollsEverythingBack()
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
                await AddReasonAfterWriteAsync(phase, context);
                if (phase == ImportPhases.Write)
                {
                    throw new InvalidOperationException("Testfehler nach dem ersten Schreiben");
                }
            });

        Assert.Equal(ExitCodes.Failure, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Testfehler nach dem ersten Schreiben", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationEndsTheRunWithExitCode5AndDropsTheRestoredCopy()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        using var cancellation = new CancellationTokenSource();
        var before = await RowCountsAsync(target.ConnectionString);

        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            afterPhase: (phase, _) =>
            {
                if (phase == ImportPhases.Read)
                {
                    cancellation.Cancel();
                }

                return Task.CompletedTask;
            },
            cancellationToken: cancellation.Token);

        Assert.Equal(ExitCodes.Cancelled, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Abgebrochen", run.Report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BackupWithoutAColumnIsAPreconditionErrorWithExitCode2()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync(("stock", "comment"));
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();

        var run = await RunAsync(target.ConnectionString, backup, folder, ImportMode.Trial);

        Assert.Equal(ExitCodes.Precondition, run.Result.ExitCode);
        Assert.Contains("stock.comment", run.Report, StringComparison.Ordinal);
    }

    /// <summary>Adds a custom movement reason, which the count check does not cover, so the run still passes.</summary>
    private static async Task AddReasonAfterWriteAsync(string phase, KilianDbContext? context)
    {
        if (phase == ImportPhases.Write)
        {
            context!.MovementReasons.Add(new MovementReason { Name = "Testgrund", FixedKind = null });
            await context.SaveChangesAsync();
        }
    }
}
