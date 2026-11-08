using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Labels;

/// <summary>How a print job reaches the label connector.</summary>
public enum LabelRelay
{
    /// <summary>Azure Web PubSub: the connector listens on the hub and fetches the job over HTTPS.</summary>
    WebPubSub,

    /// <summary>In-process test relay. Refused at startup unless the E2E test-auth switch is on.</summary>
    Test,

    /// <summary>No connector: every print answers <c>failed</c> / <c>printerOffline</c>.</summary>
    None,
}

/// <summary>Label printing settings from the <c>LabelPrinting</c> configuration section (env vars <c>LabelPrinting__*</c>).</summary>
public sealed class LabelPrintingOptions
{
    public const string SectionName = "LabelPrinting";

    public LabelRelay Relay { get; set; } = LabelRelay.WebPubSub;

    /// <summary>The Web PubSub endpoint, <c>https://&lt;name&gt;.webpubsub.azure.com</c>. Empty means <see cref="LabelRelay.None"/>.</summary>
    public string? WebPubSubEndpoint { get; set; }

    /// <summary>The Web PubSub hub.</summary>
    public string Hub { get; set; } = "labels";

    /// <summary>Pending to Expired: how long a job may wait to be fetched by the connector.</summary>
    public TimeSpan FetchTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Fetched to unknown: how long the connector may take to report a result.</summary>
    public TimeSpan ResultTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>The relay that is actually used: <see cref="LabelRelay.WebPubSub"/> without an endpoint is <see cref="LabelRelay.None"/>.</summary>
    public LabelRelay EffectiveRelay =>
        Relay == LabelRelay.WebPubSub && string.IsNullOrWhiteSpace(WebPubSubEndpoint) ? LabelRelay.None : Relay;
}

public static class LabelPrintingOptionsExtensions
{
    /// <summary>
    /// Binds <see cref="LabelPrintingOptions"/> and validates them at startup. <c>Relay = Test</c> is refused unless the E2E test-auth
    /// switch is on (<paramref name="testAuthEnabled"/>), in the same way as the test-auth fence (<c>TestAuthGuard</c>).
    /// </summary>
    public static IServiceCollection AddLabelPrintingOptions(this IServiceCollection services, bool testAuthEnabled)
    {
        services.AddOptions<LabelPrintingOptions>()
            .BindConfiguration(LabelPrintingOptions.SectionName)
            .Validate(
                options => options.Relay != LabelRelay.Test || testAuthEnabled,
                "LabelPrinting:Relay Test requires the E2E test-auth switch (Testing__EnableTestAuth and ASPNETCORE_ENVIRONMENT=E2E).")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Hub), "LabelPrinting:Hub must not be empty.")
            .Validate(options => options.FetchTimeout > TimeSpan.Zero, "LabelPrinting:FetchTimeout must be positive.")
            .Validate(options => options.ResultTimeout > TimeSpan.Zero, "LabelPrinting:ResultTimeout must be positive.")
            .ValidateOnStart();
        return services;
    }
}
