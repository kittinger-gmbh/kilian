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

        Assert.False(await relay.IsConnectedAsync(Guid.NewGuid(), CancellationToken.None));
        await relay.RingJobAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None);
        await relay.RingCommandAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None);
        Assert.Null(await relay.ConnectUrlAsync(Guid.NewGuid(), CancellationToken.None));
        await relay.CloseConnectionsAsync(Guid.NewGuid(), CancellationToken.None);
    }

    [Fact]
    public async Task TestRelay_ReportsAPrinterOnlyAfterItWasConnected()
    {
        var relay = Relay(("LabelPrinting:Relay", "Test"));
        var printerId = Guid.NewGuid();

        var test = Assert.IsType<TestLabelRelay>(relay);
        Assert.False(await relay.IsConnectedAsync(printerId, CancellationToken.None));
        test.SetConnected(printerId, true);
        Assert.True(await relay.IsConnectedAsync(printerId, CancellationToken.None));
        Assert.NotNull(await relay.ConnectUrlAsync(printerId, CancellationToken.None));
    }

    [Fact]
    public void UserIdOfAPrinter_IsPrinterAndTheIdInDFormat()
    {
        var printerId = Guid.Parse("0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b");

        Assert.Equal("printer-0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b", WebPubSubLabelRelay.UserIdOf(printerId));
    }

    [Fact]
    public void ClearQueueCommandFrame_CarriesTheCommandIdAndTheCommandName()
    {
        var commandId = Guid.Parse("0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b");

        var frame = WebPubSubLabelRelay.CommandFrame(commandId);

        Assert.Equal("{\"commandId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"command\":\"clearQueue\"}", frame);
    }
}
