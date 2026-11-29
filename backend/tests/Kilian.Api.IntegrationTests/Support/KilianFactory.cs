using System.Net.Http.Headers;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kilian.Api.IntegrationTests.Support;

/// <summary>
/// Hosts the real application. The JWT bearer handler is reconfigured to trust the test signing key,
/// so tokens are validated by the real handler. Settings with a <c>null</c> value are removed.
/// Every instance (one per test class through <c>IClassFixture</c>) creates its own uniquely named database on the
/// server in <c>KILIAN_TEST_SQL</c>, lets the app apply the migrations at startup, and drops the database on dispose.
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

    private void CreateDatabase()
    {
        using var connection = new SqlConnection(_serverConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{_databaseName}]";
        command.ExecuteNonQuery();
    }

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
