using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kilian.Api.Data;

public static class DataExtensions
{
    public const string ConnectionStringName = "Kilian";

    /// <summary>The command timeout while applying migrations at startup (only the migration commands, not requests).</summary>
    public static readonly TimeSpan MigrationCommandTimeout = TimeSpan.FromMinutes(10);

    public static IServiceCollection AddKilianData(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<KilianDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName);
            options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
        });
        return services;
    }

    /// <summary>
    /// Applies pending migrations. Call before the app starts listening; an exception here ends the process,
    /// so the platform keeps the previous revision serving.
    /// </summary>
    public static async Task MigrateKilianDataAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        if (IsBuildTimeTool())
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        // Data repairs and index builds over the whole ledger outlast the default 30 s on Azure SQL Basic (5 DTU).
        db.Database.SetCommandTimeout(MigrationCommandTimeout);
        await db.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// The build-time OpenAPI generator and <c>dotnet ef</c> start the app only to inspect it; they must not touch a database.
    /// </summary>
    private static bool IsBuildTimeTool() =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is "GetDocument.Insider" or "ef" or "dotnet-ef";
}
