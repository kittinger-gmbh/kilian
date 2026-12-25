using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Logging.Debug;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kilian.Api.IntegrationTests.Support;

/// <summary>
/// Hosts the real application. The JWT bearer handler is reconfigured to trust the test signing key,
/// so tokens are validated by the real handler. Settings with a <c>null</c> value are removed.
/// Every instance (one per test class through <c>IClassFixture</c>) gets its own uniquely named database on the
/// server in <c>KILIAN_TEST_SQL</c> and drops it on dispose. Migrating 16+ migrations per instance is slow, so once per
/// test process a template database (named after a hash of the migration ids) is migrated to the latest migration and
/// backed up (<c>BACKUP ... COPY_ONLY</c>); each instance <c>RESTORE</c>s that backup under its own name, and the migration
/// the app runs at startup finds the database current and does nothing. A template of an earlier run with the same
/// migrations is reused. The app logs at Warning and above to the console; <see cref="LogProvider"/> still receives all levels.
/// Without <c>KILIAN_TEST_SQL</c> construction throws: the tests fail, they are never skipped.
/// </summary>
public sealed class KilianFactory : WebApplicationFactory<Program>
{
    public const string TenantId = "22222222-2222-2222-2222-222222222222";
    public const string ClientId = "33333333-3333-3333-3333-333333333333";
    public const string SqlEnvironmentVariable = "KILIAN_TEST_SQL";

    /// <summary>The instant <see cref="Time"/> reports until a test moves it.</summary>
    public static readonly DateTimeOffset FixedNow = new(2026, 3, 14, 9, 26, 53, TimeSpan.Zero);

    public static readonly string Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private static readonly object TemplateLock = new();
    private static TemplateInfo? _template;

    private readonly string _webRoot;
    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings;
    private readonly string _serverConnectionString;
    private readonly string _databaseName;
    private readonly bool _ownsDatabase;

    public KilianFactory()
        : this("Development", null)
    {
    }

    /// <summary>
    /// Starts a second host against the database of <paramref name="previous"/> (restart simulation, SC-004).
    /// The new instance neither creates nor drops that database; the instance that created it drops it on dispose,
    /// so dispose the new instance first.
    /// </summary>
    internal KilianFactory(KilianFactory previous)
        : this("Development", null, previous._databaseName, ownsDatabase: false)
    {
    }

    internal KilianFactory(string environment, IReadOnlyDictionary<string, string?>? settings)
        : this(environment, settings, databaseName: null, ownsDatabase: true)
    {
    }

    private KilianFactory(
        string environment,
        IReadOnlyDictionary<string, string?>? settings,
        string? databaseName,
        bool ownsDatabase)
    {
        _environment = environment;
        _serverConnectionString = Environment.GetEnvironmentVariable(SqlEnvironmentVariable) is { Length: > 0 } server
            ? server
            : throw new InvalidOperationException(
                $"The integration tests need a SQL Server: set the environment variable {SqlEnvironmentVariable} to a connection string " +
                "for the server (no database), for example \"Server=kilian-sql,1433;User Id=sa;Password=...;TrustServerCertificate=True\". " +
                "See CLAUDE.md and specs/002-vendor-management/quickstart.md.");
        _ownsDatabase = ownsDatabase;
        _databaseName = databaseName ?? "kilian_test_" + Guid.NewGuid().ToString("N");
        if (ownsDatabase)
        {
            CreateDatabase();
        }

        _settings = new Dictionary<string, string?>
        {
            ["Auth:TenantId"] = TenantId,
            ["Auth:ClientId"] = ClientId,
            // Feature 012: the automatic receipt printer waits up to 3 s per recorded transaction; the suites that do not test printing leave it off, the ones that do
            // set "Receipts:AutoPrint:Enabled" to true (and shorten its intervals) in their own settings.
            ["Receipts:AutoPrint:Enabled"] = "false",
            ["ConnectionStrings:Kilian"] = new SqlConnectionStringBuilder(_serverConnectionString)
            {
                InitialCatalog = _databaseName,
            }.ConnectionString,
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            _settings[key] = value;
        }

        _webRoot = Path.Combine(Path.GetTempPath(), "kilian-wwwroot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><html><body>KILIAN-SPA-SHELL</body></html>");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "app-abc123.js"), "console.log('hi');");
    }

    public TestJwt Jwt { get; } = new();

    /// <summary>A logger provider added to the host (set before the first request), to read the log lines the app writes.</summary>
    public Microsoft.Extensions.Logging.ILoggerProvider? LogProvider { get; set; }

    /// <summary>The <see cref="TimeProvider"/> the app uses: fixed at <see cref="FixedNow"/>; call <see cref="FakeTimeProvider.Advance"/> to move it.</summary>
    public FakeTimeProvider Time { get; } = new(FixedNow);

    /// <summary>Connection string of this factory's database, for tests that inspect or seed it directly.</summary>
    public string ConnectionString => _settings["ConnectionStrings:Kilian"]!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.UseWebRoot(_webRoot);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        // The default providers log every EF command and request at Information: hundreds of thousands of lines per run.
        builder.ConfigureLogging(logging => logging
            .AddFilter<ConsoleLoggerProvider>(null, LogLevel.Warning)
            .AddFilter<DebugLoggerProvider>(null, LogLevel.Warning));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            // No-op until JWT bearer is registered; trusts the test key once it is.
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = new Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration
                {
                    Issuer = Issuer,
                };
                options.Configuration.SigningKeys.Add(Jwt.SigningKey);
                options.TokenValidationParameters.IssuerSigningKey = Jwt.SigningKey;
            });
            // The OIDC metadata probe must not hit the network in tests.
            services.AddSingleton<IOidcMetadataProbe, StubOidcMetadataProbe>();
            if (LogProvider is { } logProvider)
            {
                services.AddLogging(logging => logging.AddProvider(logProvider).SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Trace));
            }
        });
    }

    public HttpClient CreateClientAs(Caller caller)
    {
        var client = CreateClient();
        if (caller != Caller.Anonymous)
        {
            var token = Jwt.Mint(TestJwt.For(caller));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Jwt.Dispose();
            if (_ownsDatabase)
            {
                DropDatabase();
            }
            try
            {
                Directory.Delete(_webRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Restores the migrated template under this factory's database name.</summary>
    private void CreateDatabase()
    {
        var template = GetTemplate(_serverConnectionString);
        var dataFile = Path.Combine(template.DataDirectory, _databaseName + ".mdf");
        var logFile = Path.Combine(template.LogDirectory, _databaseName + "_log.ldf");
        Execute(
            _serverConnectionString,
            $"RESTORE DATABASE [{_databaseName}] FROM DISK = @bak WITH MOVE @data TO @dataFile, MOVE @log TO @logFile, REPLACE",
            ("@bak", template.BackupFile),
            ("@data", template.DataLogicalName),
            ("@log", template.LogLogicalName),
            ("@dataFile", dataFile),
            ("@logFile", logFile));
    }

    private static TemplateInfo GetTemplate(string serverConnectionString)
    {
        lock (TemplateLock)
        {
            return _template ??= BuildTemplate(serverConnectionString);
        }
    }

    private static TemplateInfo BuildTemplate(string serverConnectionString)
    {
        // Named after the migration set, so a template made from other migrations is never reused.
        using var probe = new KilianDbContext(new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer(serverConnectionString).Options);
        var migrations = string.Join('\n', probe.Database.GetMigrations());
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(migrations)))[..16].ToLowerInvariant();
        var templateName = "kilian_template_" + hash;

        using var connection = new SqlConnection(serverConnectionString);
        connection.Open();
        // Serializes concurrent test processes on the same server.
        using var applock = connection.CreateCommand();
        applock.CommandText = "EXEC sp_getapplock @Resource = @name, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 600000";
        applock.Parameters.AddWithValue("@name", templateName);
        applock.ExecuteNonQuery();

        string dataDirectory, logDirectory, backupDirectory;
        using (var paths = connection.CreateCommand())
        {
            paths.CommandText = """
                SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(512)),
                       CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(512)),
                       CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(512))
                """;
            using var reader = paths.ExecuteReader();
            reader.Read();
            dataDirectory = reader.GetString(0);
            logDirectory = reader.GetString(1);
            backupDirectory = reader.IsDBNull(2) ? dataDirectory : reader.GetString(2);
        }

        var backupFile = Path.Combine(backupDirectory, templateName + ".bak").Replace('\\', '/');
        if (!TryReadFileList(connection, backupFile, out var logicalNames))
        {
            Execute(serverConnectionString, $"IF DB_ID('{templateName}') IS NOT NULL BEGIN ALTER DATABASE [{templateName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{templateName}]; END");
            Execute(serverConnectionString, $"CREATE DATABASE [{templateName}]");
            var options = new DbContextOptionsBuilder<KilianDbContext>()
                .UseSqlServer(new SqlConnectionStringBuilder(serverConnectionString) { InitialCatalog = templateName }.ConnectionString)
                .Options;
            using (var db = new KilianDbContext(options))
            {
                db.Database.SetCommandTimeout(DataExtensions.MigrationCommandTimeout);
                db.Database.Migrate();
            }

            SqlConnection.ClearAllPools();
            Execute(serverConnectionString, $"BACKUP DATABASE [{templateName}] TO DISK = @bak WITH INIT, COPY_ONLY", ("@bak", backupFile));
            Execute(serverConnectionString, $"ALTER DATABASE [{templateName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{templateName}]");
            TryReadFileList(connection, backupFile, out logicalNames);
        }

        using var release = connection.CreateCommand();
        release.CommandText = "EXEC sp_releaseapplock @Resource = @name, @LockOwner = 'Session'";
        release.Parameters.AddWithValue("@name", templateName);
        release.ExecuteNonQuery();

        return new TemplateInfo(backupFile, logicalNames.Data, logicalNames.Log, dataDirectory, logDirectory);
    }

    private static bool TryReadFileList(SqlConnection connection, string backupFile, out (string Data, string Log) names)
    {
        names = default;
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "RESTORE FILELISTONLY FROM DISK = @bak";
            command.Parameters.AddWithValue("@bak", backupFile);
            using var reader = command.ExecuteReader();
            string? data = null, log = null;
            while (reader.Read())
            {
                var logical = reader.GetString(reader.GetOrdinal("LogicalName"));
                if (string.Equals(reader.GetString(reader.GetOrdinal("Type")), "L", StringComparison.Ordinal))
                {
                    log = logical;
                }
                else
                {
                    data ??= logical;
                }
            }

            if (data is null || log is null)
            {
                return false;
            }

            names = (data, log);
            return true;
        }
        catch (SqlException)
        {
            return false;
        }
    }

    private static void Execute(string connectionString, string sql, params (string Name, string Value)[] parameters)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 600;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private sealed record TemplateInfo(string BackupFile, string DataLogicalName, string LogLogicalName, string DataDirectory, string LogDirectory);

    private void DropDatabase()
    {
        try
        {
            SqlConnection.ClearAllPools();
            using var connection = new SqlConnection(_serverConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                $"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]";
            command.ExecuteNonQuery();
        }
        catch (SqlException)
        {
            // Best effort: a leftover kilian_test_* database must not fail the run.
        }
    }

    private sealed class StubOidcMetadataProbe : IOidcMetadataProbe
    {
        public Task<bool> IsReachableAsync(string metadataUrl, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
