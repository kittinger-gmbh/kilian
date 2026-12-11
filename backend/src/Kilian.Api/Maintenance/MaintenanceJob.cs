using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Maintenance;

/// <summary>
/// <c>dotnet Kilian.Api.dll --job maintenance</c> (feature 015 R1, FR-046a): the daily job of the Container Apps Job
/// <c>kilian-maintenance</c>. A plain host (no web host, no migrations: the web app owns them) runs the retention sweep once and exits
/// with 0, or with 1 when the database cannot be reached, the latest migration is missing from <c>__EFMigrationsHistory</c>, or at least
/// one customer failed. Logs ids and counts only.
/// <para>
/// Configuration: the app's own (<c>ConnectionStrings__Kilian</c>, <c>APPLICATIONINSIGHTS_CONNECTION_STRING</c>). Outside Production
/// <c>Maintenance__Now</c> (an ISO 8601 instant) replaces the clock, so an end-to-end test can run the job on a chosen day.
/// </para>
/// </summary>
public static class MaintenanceJob
{
    public const string JobArgument = "--job";
    public const string JobName = "maintenance";
    public const string FakeNowSetting = "Maintenance:Now";

    private const string LogCategory = "Kilian.Api.Maintenance";

    /// <summary>True for <c>--job maintenance</c>.</summary>
    public static bool IsRequested(string[] args)
    {
        var at = Array.IndexOf(args, JobArgument);
        return at >= 0 && at + 1 < args.Length && string.Equals(args[at + 1], JobName, StringComparison.Ordinal);
    }

    /// <summary>Runs the job once; the result is the process exit code.</summary>
    public static async Task<int> RunAsync(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.AddKilianTelemetry();
        builder.Services.AddKilianData();
        if (!builder.Environment.IsProduction() && DateTimeOffset.TryParse(builder.Configuration[FakeNowSetting], out var fakeNow))
        {
            builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(fakeNow));
        }

        using var host = builder.Build();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        var exitCode = 1;
        try
        {
            logger.LogInformation("Maintenance job started");
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            if (await MissingMigrationAsync(db) is { } missing)
            {
                logger.LogError("Maintenance job failed: migration {Migration} is missing from __EFMigrationsHistory", missing);
            }
            else
            {
                var result = await CustomerRetention.SweepAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>(), logger);
                exitCode = result.HasFailures ? 1 : 0;
                logger.LogInformation("Maintenance job finished {Failed}", result.Failed);
            }
        }
        catch (Exception exception)
        {
            // The type only: a message may carry the connection string or personal values.
            logger.LogError("Maintenance job failed: {ErrorType}", exception.GetType().Name);
        }

        // Disposing the host flushes the telemetry exporters before the process ends.
        return exitCode;
    }

    /// <summary>The latest migration of this build when the database has not applied it, else <c>null</c>.</summary>
    private static async Task<string?> MissingMigrationAsync(KilianDbContext db)
    {
        var required = db.Database.GetMigrations().LastOrDefault();
        if (required is null)
        {
            return null;
        }

        var applied = await db.Database.GetAppliedMigrationsAsync();
        return applied.Contains(required) ? null : required;
    }

    /// <summary>A clock stopped at one instant (the non-production <c>Maintenance__Now</c>).</summary>
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
