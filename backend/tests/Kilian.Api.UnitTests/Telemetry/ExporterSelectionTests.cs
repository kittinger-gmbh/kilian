using Kilian.Api.Telemetry;
using Microsoft.Extensions.Configuration;

namespace Kilian.Api.UnitTests.Telemetry;

public sealed class ExporterSelectionTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();

    [Fact]
    public void AzureMonitor_WhenConnectionStringIsSet()
    {
        var config = Config(("APPLICATIONINSIGHTS_CONNECTION_STRING", "InstrumentationKey=abc"));

        Assert.Equal(TelemetryExporter.AzureMonitor, TelemetryExtensions.SelectExporter(config));
    }

    [Fact]
    public void Otlp_WhenOnlyOtlpEndpointIsSet()
    {
        var config = Config(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://collector:4317"));

        Assert.Equal(TelemetryExporter.Otlp, TelemetryExtensions.SelectExporter(config));
    }

    [Fact]
    public void AzureMonitorWins_WhenBothAreSet()
    {
        var config = Config(
            ("APPLICATIONINSIGHTS_CONNECTION_STRING", "InstrumentationKey=abc"),
            ("OTEL_EXPORTER_OTLP_ENDPOINT", "http://collector:4317"));

        Assert.Equal(TelemetryExporter.AzureMonitor, TelemetryExtensions.SelectExporter(config));
    }

    [Fact]
    public void None_WhenNothingIsSet()
    {
        Assert.Equal(TelemetryExporter.None, TelemetryExtensions.SelectExporter(Config()));
    }

    [Fact]
    public void None_WhenValuesAreBlank()
    {
        var config = Config(
            ("APPLICATIONINSIGHTS_CONNECTION_STRING", " "),
            ("OTEL_EXPORTER_OTLP_ENDPOINT", ""));

        Assert.Equal(TelemetryExporter.None, TelemetryExtensions.SelectExporter(config));
    }
}
