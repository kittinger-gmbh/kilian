using System.Diagnostics;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Maintenance;

/// <summary>
/// <c>dotnet Kilian.Api.dll --job maintenance</c> (feature 015, US5, R1, FR-046a): the job runs the retention step once, on a plain host (no web
/// host, no migrations), exits 0 on success and 1 when the step fails or the migration it needs is missing from <c>__EFMigrationsHistory</c>.
/// Run as a child process, the way the Container Apps Job runs it. Written before the branch in <c>Program.cs</c> (T102): until then the
/// process starts the web host, which never exits, so these tests fail on the timeout.
/// </summary>
public sealed class MaintenanceJobTests
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromMinutes(2);

    [Fact]
    public async Task Job_ExitsWithZero_OnSuccess()
    {
        using var factory = new KilianFactory();
        _ = factory.CreateClient(); // the web app migrates the database on start; the job never does

        var run = await RunJob(factory.ConnectionString);

        Assert.True(run.ExitCode == 0, $"Exit code {run.ExitCode}. Output:\n{run.Output}");
        Assert.Contains("Maintenance job finished", run.Output);
    }

    [Fact]
    public async Task Job_ExitsWithOne_WhenTheRequiredMigrationIsMissing_AndAppliesNothing()
    {
        using var factory = new KilianFactory();
        _ = factory.CreateClient();
        var latest = await CustomerApi.Scalar<string>(factory, "SELECT TOP 1 MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC");
        await PosTestData.ExecuteAsync(factory, "DELETE FROM __EFMigrationsHistory WHERE MigrationId = @id", ("@id", latest));

        var run = await RunJob(factory.ConnectionString);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Maintenance job failed: migration", run.Output);
        // No migrations: the job does not apply the missing one (the web app owns them).
        Assert.Equal(0, await CustomerApi.Scalar<int>(factory, "SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = @id", ("@id", latest)));
    }

    [Fact]
    public async Task Job_ExitsWithOne_WhenTheDatabaseCannotBeReached()
    {
        using var factory = new KilianFactory();
        _ = factory.CreateClient();
        var builder = new SqlConnectionStringBuilder(factory.ConnectionString) { InitialCatalog = "kilian_missing_" + Guid.NewGuid().ToString("N") };

        var run = await RunJob(builder.ConnectionString);

        Assert.Equal(1, run.ExitCode);
        // The job path ran and reported the failure itself (the web host would crash with an unhandled exception instead).
        Assert.Contains("Maintenance job failed", run.Output);
        Assert.DoesNotContain("Unhandled exception", run.Output);
    }

    private static async Task<(int ExitCode, string Output)> RunJob(string connectionString)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Kilian.Api.dll"));
        start.ArgumentList.Add("--job");
        start.ArgumentList.Add("maintenance");
        start.Environment["ConnectionStrings__Kilian"] = connectionString;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(ExitTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            Assert.Fail($"The job did not exit within {ExitTimeout.TotalMinutes} minutes (a web host keeps running).");
        }

        return (process.ExitCode, await output + await errors);
    }
}
