using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Labels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.UnitTests.Labels;

/// <summary>Per-printer routing of the test relay (feature 011, research R5, T011).</summary>
public sealed class LabelRelayPerPrinterTests
{
    private static readonly Guid PrinterA = Guid.Parse("10000000-0000-0000-0000-00000000000a");
    private static readonly Guid PrinterB = Guid.Parse("20000000-0000-0000-0000-00000000000b");

    private static TestLabelRelay Relay()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["LabelPrinting:Relay"] = "Test" })
            .Build();
        // The fake's background loop never runs in these tests, so an empty provider only supplies the scope factory it needs.
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return new TestLabelRelay(new FakeLabelConnector(configuration, scopes, Microsoft.Extensions.Logging.Abstractions.NullLogger<FakeLabelConnector>.Instance));
    }

    [Fact]
    public async Task Presence_IsAnsweredPerPrinter()
    {
        var relay = Relay();
        relay.SetConnected(PrinterA, true);

        Assert.True(await relay.IsConnectedAsync(PrinterA, CancellationToken.None));
        Assert.False(await relay.IsConnectedAsync(PrinterB, CancellationToken.None));
    }

    [Fact]
    public async Task Rings_AreRecordedPerPrinter()
    {
        var relay = Relay();
        var job = Guid.NewGuid();

        await relay.RingJobAsync(PrinterA, job, CancellationToken.None);

        Assert.Equal([job], relay.RingsFor(PrinterA));
        Assert.Empty(relay.RingsFor(PrinterB));
    }

    [Fact]
    public async Task CommandRings_AreRecordedPerPrinter()
    {
        var relay = Relay();
        var command = Guid.NewGuid();

        await relay.RingCommandAsync(PrinterB, command, CancellationToken.None);

        Assert.Equal([command], relay.CommandRingsFor(PrinterB));
        Assert.Empty(relay.CommandRingsFor(PrinterA));
    }
}
