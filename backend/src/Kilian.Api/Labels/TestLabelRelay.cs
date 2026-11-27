using System.Collections.Concurrent;
using Kilian.Api.Hosting.TestAuth;

namespace Kilian.Api.Labels;

/// <summary>
/// The relay of the integration and E2E tests (<c>LabelPrinting:Relay = Test</c>, refused at startup unless the test-auth switch is on). It
/// keeps presence and the rings per printer; a job or command ring goes to the in-process <see cref="FakeLabelConnector"/> (E2E). Integration tests
/// turn the fake off and play the connector themselves over HTTP.
/// </summary>
public sealed class TestLabelRelay(FakeLabelConnector connector) : ILabelRelay
{
    private readonly ConcurrentDictionary<Guid, bool> _connected = new();
    private readonly ConcurrentDictionary<Guid, List<Guid>> _rings = new();
    private readonly ConcurrentDictionary<Guid, List<Guid>> _commandRings = new();

    /// <summary>Sets the presence of a printer (test helper).</summary>
    public void SetConnected(Guid printerId, bool connected) => _connected[printerId] = connected;

    /// <summary>The job ids rung to a printer, in ring order (test helper).</summary>
    public IReadOnlyList<Guid> RingsFor(Guid printerId) => Snapshot(_rings, printerId);

    /// <summary>The command ids sent to a printer, in order (test helper).</summary>
    public IReadOnlyList<Guid> CommandRingsFor(Guid printerId) => Snapshot(_commandRings, printerId);

    public Task<bool> IsConnectedAsync(Guid printerId, CancellationToken cancellationToken) =>
        Task.FromResult(_connected.TryGetValue(printerId, out var connected) && connected);

    public Task RingJobAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken)
    {
        Append(_rings, printerId, jobId);
        connector.Ring(printerId, jobId);
        return Task.CompletedTask;
    }

    public Task RingCommandAsync(Guid printerId, Guid commandId, CancellationToken cancellationToken)
    {
        Append(_commandRings, printerId, commandId);
        connector.RingCommand(printerId, commandId);
        return Task.CompletedTask;
    }

    public Task<Uri?> ConnectUrlAsync(Guid printerId, CancellationToken cancellationToken) =>
        Task.FromResult<Uri?>(new Uri("wss://test.invalid/client/hubs/labels?access_token=test"));

    public Task CloseConnectionsAsync(Guid printerId, CancellationToken cancellationToken)
    {
        _connected[printerId] = false;
        return Task.CompletedTask;
    }

    private static void Append(ConcurrentDictionary<Guid, List<Guid>> store, Guid printerId, Guid id)
    {
        var list = store.GetOrAdd(printerId, _ => []);
        lock (list)
        {
            list.Add(id);
        }
    }

    private static IReadOnlyList<Guid> Snapshot(ConcurrentDictionary<Guid, List<Guid>> store, Guid printerId)
    {
        if (!store.TryGetValue(printerId, out var list))
        {
            return [];
        }

        lock (list)
        {
            return list.ToArray();
        }
    }
}
