using System.Net.WebSockets;
using System.Text;

namespace Kilian.LabelConnector;

/// <summary>Asks KILIAN for the Web PubSub client URL of this installation (printer).</summary>
public interface INegotiator
{
    Task<Uri> NegotiateAsync(CancellationToken cancellationToken);
}

/// <summary>The real doorbell transport: KILIAN negotiates the URL, then a <see cref="ClientWebSocket"/> connects to Web PubSub.</summary>
public sealed class WebSocketDoorbellTransport(INegotiator client) : IDoorbellTransport
{
    /// <summary>Keep-alive interval (contracts/connector.md, "Connection to Web PubSub").</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(30);

    public Task<Uri> NegotiateAsync(CancellationToken cancellationToken) => client.NegotiateAsync(cancellationToken);

    public async Task<IDoorbellConnection> ConnectAsync(Uri url, CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = KeepAlive;
        try
        {
            await socket.ConnectAsync(url, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new Connection(socket);
    }

    private sealed class Connection(ClientWebSocket socket) : IDoorbellConnection
    {
        private const int MaxMessageBytes = 64 * 1024;

        private readonly byte[] _buffer = new byte[4096];

        public async Task<DoorbellFrame?> ReceiveAsync(CancellationToken cancellationToken)
        {
            using var message = new MemoryStream();
            while (true)
            {
                var result = await socket.ReceiveAsync(_buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                if (message.Length + result.Count > MaxMessageBytes)
                {
                    throw new InvalidDataException("A doorbell frame is larger than 64 KB.");
                }

                message.Write(_buffer, 0, result.Count);
                if (result.EndOfMessage)
                {
                    return result.MessageType == WebSocketMessageType.Text
                        ? new DoorbellFrame(true, Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length))
                        : new DoorbellFrame(false, null);
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            socket.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
