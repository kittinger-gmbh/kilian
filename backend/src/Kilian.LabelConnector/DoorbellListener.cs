using System.Text.Json;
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
/// Keeps the doorbell connection open. Each text frame <c>{"jobId":"…"}</c> rings the worker with a job, each frame
/// <c>{"commandId":"…","command":"clearQueue"}</c> with a command; anything else is ignored with a warning. On close or error it waits <see cref="BackoffFor"/> and negotiates again.
/// </summary>
/// <remarks>
/// The failure counter that drives the back-off (1, 2, 4 … 60 s) resets only after a connection that stayed up for at least
/// <see cref="StableConnection"/> (60 s). A connection that closes at once, as when the service rejects the token, therefore
/// keeps backing off instead of reconnecting every second; a long-lived connection that drops starts again at 1 s.
/// </remarks>
public sealed class DoorbellListener
{
    /// <summary>How long a connection must stay up before the next failure starts the back-off from 1 s again.</summary>
    public static readonly TimeSpan StableConnection = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);

    private readonly IDoorbellTransport _transport;
    private readonly IJobDoorbell _doorbell;
    private readonly TimeProvider _time;
    private readonly ILogger<DoorbellListener> _logger;
    private readonly IStateReporter? _state;

    public DoorbellListener(
        IDoorbellTransport transport,
        IJobDoorbell doorbell,
        TimeProvider time,
        ILogger<DoorbellListener> logger,
        IStateReporter? state = null)
    {
        _state = state;
        _transport = transport;
        _doorbell = doorbell;
        _time = time;
        _logger = logger;
    }

    /// <summary>Back-off before reconnect attempt <paramref name="failures"/> (0-based): 1, 2, 4 … 60 s, then 60 s.</summary>
    public static TimeSpan BackoffFor(int failures)
    {
        if (failures < 0)
        {
            failures = 0;
        }

        return failures >= 6 ? MaxBackoff : TimeSpan.FromSeconds(1 << failures);
    }

    /// <summary>Runs until <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var failures = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var connectedAt = default(DateTimeOffset?);
                try
                {
                    var url = await _transport.NegotiateAsync(cancellationToken);
                    await using var connection = await _transport.ConnectAsync(url, cancellationToken);
                    connectedAt = _time.GetUtcNow();
                    _logger.LogInformation("Connected to the doorbell.");

                    // KILIAN shows the printer as connected from now on: send the current state again, even when it did not change.
                    _state?.OnConnected();
                    await ReceiveAsync(connection, cancellationToken);
                    _logger.LogWarning("The doorbell connection was closed.");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(exception, "The doorbell connection failed.");
                }

                if (connectedAt is { } start && _time.GetUtcNow() - start >= StableConnection)
                {
                    failures = 0;
                }

                var delay = BackoffFor(failures);
                failures++;
                _logger.LogWarning("Reconnecting to the doorbell in {Delay} s (attempt {Attempt}).", delay.TotalSeconds, failures);
                await Task.Delay(delay, _time, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    private async Task ReceiveAsync(IDoorbellConnection connection, CancellationToken cancellationToken)
    {
        while (await connection.ReceiveAsync(cancellationToken) is { } frame)
        {
            if (frame is { IsText: true, Text: { } text } && TryReadJobId(text, out var jobId))
            {
                _doorbell.Ring(jobId);
            }
            else if (frame is { IsText: true, Text: { } commandText } && TryReadClearQueue(commandText, out var commandId))
            {
                _doorbell.RingCommand(commandId);
            }
            else
            {
                _logger.LogWarning("A doorbell frame was ignored: it is not a text frame with a jobId or a clearQueue command.");
            }
        }
    }

    private static bool TryReadClearQueue(string text, out Guid commandId)
    {
        commandId = Guid.Empty;
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("command", out var command)
                && command.ValueKind == JsonValueKind.String
                && command.GetString() == "clearQueue"
                && root.TryGetProperty("commandId", out var property)
                && property.ValueKind == JsonValueKind.String
                && Guid.TryParse(property.GetString(), out commandId);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadJobId(string text, out Guid jobId)
    {
        jobId = Guid.Empty;
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("jobId", out var property)
                && property.ValueKind == JsonValueKind.String
                && Guid.TryParse(property.GetString(), out jobId);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
