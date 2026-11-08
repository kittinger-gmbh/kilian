namespace Kilian.Api.Labels;

/// <summary>
/// How KILIAN reaches the label connector (research R2, R9): the connector is a client of the relay, never a server. The relay only rings a
/// doorbell with the job id; the connector fetches the job over HTTPS.
/// </summary>
public interface ILabelRelay
{
    /// <summary>Whether the connector is connected right now. When it is not, a print answers <c>failed</c> / <c>printerOffline</c> at once.</summary>
    Task<bool> IsConnectorOnlineAsync(CancellationToken cancellationToken);

    /// <summary>Rings the connector with <c>{"jobId":"…"}</c>; the message carries no other data.</summary>
    Task RingAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>The client URL (valid 60 minutes) the connector connects to, or <c>null</c> when no relay is configured.</summary>
    Task<Uri?> ConnectUrlAsync(CancellationToken cancellationToken);
}

/// <summary>No relay (<c>LabelPrinting:Relay = None</c>, or Web PubSub without an endpoint): the connector is never online.</summary>
public sealed class NoLabelRelay : ILabelRelay
{
    public Task<bool> IsConnectorOnlineAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public Task RingAsync(Guid jobId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<Uri?> ConnectUrlAsync(CancellationToken cancellationToken) => Task.FromResult<Uri?>(null);
}
