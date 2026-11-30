using Kilian.Import.Cli;
using Kilian.Import.Report;
using Kilian.Import.Tests.Support;
using static Kilian.Import.Tests.Support.ImportHarness;

namespace Kilian.Import.Tests.Integration;

/// <summary>
/// Cancellation of a run (research R4, contracts/cli.md: Ctrl+C cancels, rolls back and stops the restored copy). Needs
/// <c>KILIAN_TEST_SQL</c>.
/// </summary>
public sealed class CancellationTests
{
    [Fact]
    public async Task CancellationInTheWritePhaseRollsBackDropsTheCopyAndEndsWithExitCode5()
    {
        await using var target = await TargetDatabase.CreateAsync();
        await using var source = await LegacyDatabaseBuilder.CreateAsync();
        source.Clean();
        var backup = await source.BackupAsync();
        using var folder = new TempFolder();
        using var cancellation = new CancellationTokenSource();
        var before = await RowCountsAsync(target.ConnectionString);
        string? restoredCopy = null;

        // The token is cancelled as the write phase ends, while the writes are still inside the open transaction; the next step of the
        // run (the verification query) then fails with the cancellation.
        var run = await RunAsync(
            target.ConnectionString,
            backup,
            folder,
            ImportMode.Import,
            afterPhase: (phase, _) =>
            {
                if (phase == ImportPhases.Write)
                {
                    cancellation.Cancel();
                }

                return Task.CompletedTask;
            },
            cancellationToken: cancellation.Token,
            afterRestore: name => restoredCopy = name);

        Assert.Equal(ExitCodes.Cancelled, run.Result.ExitCode);
        Assert.Equal(before, await RowCountsAsync(target.ConnectionString));
        Assert.Contains("Ergebnis: Abgebrochen", run.Report, StringComparison.Ordinal);
        Assert.NotNull(restoredCopy);
        Assert.False(await TestSql.DatabaseExistsAsync(restoredCopy!));
    }
}
