using Kilian.Api.Auth;
using Kilian.Api.Hosting.TestAuth;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Hosting;

/// <summary>Checks that the OIDC metadata document of the identity provider can be fetched.</summary>
public interface IOidcMetadataProbe
{
    Task<bool> IsReachableAsync(string metadataUrl, CancellationToken cancellationToken);
}

public sealed class HttpOidcMetadataProbe(IHttpClientFactory httpClientFactory) : IOidcMetadataProbe
{
    public async Task<bool> IsReachableAsync(string metadataUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient("oidc-metadata");
            using var response = await client.GetAsync(metadataUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>Ready = valid <see cref="AuthOptions"/> and reachable OIDC metadata (probe result cached for 60 s).</summary>
public sealed class ReadinessHealthCheck(
    IOptions<AuthOptions> options,
    IOidcMetadataProbe probe,
    IServiceProvider services,
    TimeProvider time) : IHealthCheck
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private (string Url, bool Reachable, DateTimeOffset At)? _cached;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var auth = options.Value;
        if (!auth.TryValidate(out var error))
        {
            return HealthCheckResult.Unhealthy($"Invalid configuration: {error}");
        }

        // Fenced E2E mode runs without the identity provider.
        if (services.GetService<TestAuthSigningKey>() is not null)
        {
            return HealthCheckResult.Healthy("Test auth mode; identity provider not probed");
        }

        var url = auth.MetadataUrl;
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_cached is { } cached && cached.Url == url && now - cached.At < CacheDuration)
            {
                return cached.Reachable
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy("OIDC metadata endpoint is not reachable");
            }
        }

        var reachable = await probe.IsReachableAsync(url, cancellationToken);
        lock (_gate)
        {
            _cached = (url, reachable, now);
        }

        return reachable
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("OIDC metadata endpoint is not reachable");
    }
}

public static class HealthEndpoints
{
    public static IServiceCollection AddKilianHealth(this IServiceCollection services)
    {
        services.AddHttpClient("oidc-metadata", client => client.Timeout = TimeSpan.FromSeconds(5));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IOidcMetadataProbe, HttpOidcMetadataProbe>();
        services.AddHealthChecks().AddCheck<ReadinessHealthCheck>("ready", tags: ["ready"]);
        return services;
    }

    public static IEndpointRouteBuilder MapKilianHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous();
        endpoints.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
        return endpoints;
    }
}
