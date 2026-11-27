using System.Collections.Concurrent;

namespace Kilian.LabelConnector.Tests;

/// <summary>Records the job ids the listener rings the worker with.</summary>
internal sealed class RecordingDoorbell : IJobDoorbell
{
    public ConcurrentQueue<Guid> Rings { get; } = new();

    /// <summary>The command ids the listener rang the worker with.</summary>
    public ConcurrentQueue<Guid> Commands { get; } = new();

    public void Ring(Guid jobId) => Rings.Enqueue(jobId);

    public void RingCommand(Guid commandId) => Commands.Enqueue(commandId);
}

/// <summary>Plays back frames, then closes (null), or throws <see cref="ThenThrow"/> when it is set.</summary>
internal sealed class ScriptedConnection(IEnumerable<DoorbellFrame> frames, Exception? thenThrow = null) : IDoorbellConnection
{
    private readonly Queue<DoorbellFrame> _frames = new(frames);

    public Exception? ThenThrow { get; } = thenThrow;

    public Task<DoorbellFrame?> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (_frames.TryDequeue(out var frame))
        {
            return Task.FromResult<DoorbellFrame?>(frame);
        }

        if (ThenThrow is not null)
        {
            return Task.FromException<DoorbellFrame?>(ThenThrow);
        }

        return Task.FromResult<DoorbellFrame?>(null);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Counts negotiations and connections. <paramref name="connect"/> decides what each connection attempt returns.</summary>
internal sealed class FakeDoorbellTransport(Func<int, IDoorbellConnection> connect) : IDoorbellTransport
{
    private int _negotiations;
    private int _connections;

    public static Uri PubSubUrl { get; } = new("wss://pubsub.example.test/client/hubs/labels?access_token=test");

    public int Negotiations => Volatile.Read(ref _negotiations);

    public int Connections => Volatile.Read(ref _connections);

    public Task<Uri> NegotiateAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _negotiations);
        return Task.FromResult(PubSubUrl);
    }

    public Task<IDoorbellConnection> ConnectAsync(Uri url, CancellationToken cancellationToken)
    {
        var attempt = Interlocked.Increment(ref _connections);
        return Task.FromResult(connect(attempt));
    }
}
