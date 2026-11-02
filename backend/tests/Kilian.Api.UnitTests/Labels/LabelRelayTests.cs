using System.Text.Json;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Labels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.UnitTests.Labels;

/// <summary>The doorbell message, and which relay the options select (feature 006, T038). The Web PubSub calls themselves are checked by deployment checks.</summary>
public sealed class LabelRelayTests
{
    private static ILabelRelay Relay(params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<FakeLabelConnector>();
        services.AddLabelPrintingOptions(testAuthEnabled: true);
        services.AddLabelPrinting();
        return services.BuildServiceProvider().GetRequiredService<ILabelRelay>();
    }

    [Fact]
    public void Doorbell_IsJsonWithTheJobIdOnly()
    {
        var jobId = Guid.Parse("0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b");

        var message = WebPubSubLabelRelay.Doorbell(jobId);

        Assert.Equal("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\"}", message);
        using var document = JsonDocument.Parse(message);
        var property = Assert.Single(document.RootElement.EnumerateObject());
        Assert.Equal("jobId", property.Name);
    }

    [Fact]
    public void WebPubSubWithoutEndpoint_IsTheNoneRelay()
    {
        Assert.IsType<NoLabelRelay>(Relay());
        Assert.IsType<NoLabelRelay>(Relay(("LabelPrinting:Relay", "WebPubSub"), ("LabelPrinting:WebPubSubEndpoint", "")));
        Assert.IsType<NoLabelRelay>(Relay(("LabelPrinting:Relay", "None")));
    }

    [Fact]
    public async Task NoneRelay_IsNeverOnline_RingsNothing_AndHasNoUrl()
    {
        var relay = new NoLabelRelay();

        Assert.False(await relay.IsConnectorOnlineAsync(CancellationToken.None));
        await relay.RingAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.Null(await relay.ConnectUrlAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TestRelay_ReportsTheConnectorOnline()
    {
        var relay = Relay(("LabelPrinting:Relay", "Test"));

        Assert.IsType<TestLabelRelay>(relay);
        Assert.True(await relay.IsConnectorOnlineAsync(CancellationToken.None));
        Assert.NotNull(await relay.ConnectUrlAsync(CancellationToken.None));
    }
}
