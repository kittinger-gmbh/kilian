using Azure.Monitor.OpenTelemetry.AspNetCore;
using Kilian.Api.Hosting;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Kilian.Api.Telemetry;

public enum TelemetryExporter
{
    None,
    AzureMonitor,
    Otlp,
}

public static class TelemetryExtensions
{
    /// <summary>Azure Monitor if <c>APPLICATIONINSIGHTS_CONNECTION_STRING</c> is set, else OTLP if <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (R9/R13).</summary>
    public static TelemetryExporter SelectExporter(IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        {
            return TelemetryExporter.AzureMonitor;
        }

        return !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])
            ? TelemetryExporter.Otlp
            : TelemetryExporter.None;
    }

    /// <summary>Adds OpenTelemetry with the selected exporter. W3C trace context is the .NET default.</summary>
    public static WebApplicationBuilder AddKilianTelemetry(this WebApplicationBuilder builder)
    {
        switch (SelectExporter(builder.Configuration))
        {
            case TelemetryExporter.AzureMonitor:
                builder.Services.AddOpenTelemetry()
                    .ConfigureResource(resource => resource.AddService("kilian", serviceVersion: ReleaseVersion.Current))
                    .UseAzureMonitor();
                break;
            case TelemetryExporter.Otlp:
                builder.Services.AddOpenTelemetry()
                    .ConfigureResource(resource => resource.AddService("kilian", serviceVersion: ReleaseVersion.Current))
                    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddOtlpExporter())
                    .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddOtlpExporter());
                builder.Logging.AddOpenTelemetry(options =>
                {
                    options.IncludeFormattedMessage = true;
                    options.IncludeScopes = true;
                    options.AddOtlpExporter();
                });
                break;
            default:
                break;
        }

        return builder;
    }

    /// <summary>Adds the caller's <c>oid</c> (never tokens) to the log scope of each request.</summary>
    public static IApplicationBuilder UseUserLogScope(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Kilian.Api.Request");
            var oid = context.User.FindFirst("oid")?.Value;
            using (logger.BeginScope(new Dictionary<string, object?> { ["UserOid"] = oid }))
            {
                await next(context);
            }
        });
}
