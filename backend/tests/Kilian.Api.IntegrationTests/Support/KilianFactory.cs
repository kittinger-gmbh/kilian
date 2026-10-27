using System.Net.Http.Headers;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.IntegrationTests.Support;

/// <summary>
/// Hosts the real application. The JWT bearer handler is reconfigured to trust the test signing key,
/// so tokens are validated by the real handler. Settings with a <c>null</c> value are removed.
/// </summary>
public sealed class KilianFactory : WebApplicationFactory<Program>
{
    public const string TenantId = "22222222-2222-2222-2222-222222222222";
    public const string ClientId = "33333333-3333-3333-3333-333333333333";
    public static readonly string Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private readonly string _webRoot;
    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings;

    public KilianFactory()
        : this("Development", null)
    {
    }

    internal KilianFactory(string environment, IReadOnlyDictionary<string, string?>? settings)
    {
        _environment = environment;
        _settings = new Dictionary<string, string?>
        {
            ["Auth:TenantId"] = TenantId,
            ["Auth:ClientId"] = ClientId,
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
            try
            {
                Directory.Delete(_webRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class StubOidcMetadataProbe : IOidcMetadataProbe
    {
        public Task<bool> IsReachableAsync(string metadataUrl, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
