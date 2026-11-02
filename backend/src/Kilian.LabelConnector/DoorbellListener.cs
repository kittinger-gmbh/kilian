using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>One frame received on the doorbell socket. <see cref="Text"/> is set only for text frames.</summary>
public readonly record struct DoorbellFrame(bool IsText, string? Text);

/// <summary>An open doorbell socket.</summary>
public interface IDoorbellConnection : IAsyncDisposable
{
    /// <summary>The next frame, null when the connection was closed. Throws on a socket error.</summary>
    Task<DoorbellFrame?> ReceiveAsync(CancellationToken cancellationToken);
}

/// <summary>Negotiates the Web PubSub URL and opens the socket. The real one is T048's WebSocket transport.</summary>
public interface IDoorbellTransport
{
    Task<Uri> NegotiateAsync(CancellationToken cancellationToken);

    /// <summary>Opens a socket with no subprotocol.</summary>
    Task<IDoorbellConnection> ConnectAsync(Uri url, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps the doorbell connection open. Each text frame <c>{"jobId":"…"}</c> rings the worker; anything else is ignored with a
/// warning. On close or error it reconnects after <see cref="BackoffFor"/> and negotiates again. STUB: the body is T048.
/// </summary>
public sealed class DoorbellListener
{
    public DoorbellListener(
        IDoorbellTransport transport,
        IJobDoorbell doorbell,
        TimeProvider time,
        ILogger<DoorbellListener> logger) =>
        throw new NotImplementedException("T048: DoorbellListener is not implemented yet.");

    /// <summary>Back-off before reconnect attempt <paramref name="failures"/> (0-based): 1, 2, 4 … 60 s, then 60 s.</summary>
    public static TimeSpan BackoffFor(int failures) => throw new NotImplementedException("T048: DoorbellListener.BackoffFor is not implemented yet.");

    /// <summary>Runs until <paramref name="cancellationToken"/> is cancelled.</summary>
    public Task RunAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException("T048: DoorbellListener is not implemented yet.");
}
