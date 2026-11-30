namespace Kilian.Api.Labels;

/// <summary>
/// How KILIAN reaches the label connectors (research R2, R5, R9): each printer's installation is a client of the relay, never a server.
/// The relay is per printer (user <c>printer-&lt;id&gt;</c>): a ring or a command reaches only that printer's installation. A ring carries
/// the job id only; the connector fetches the job over HTTPS.
/// </summary>
public interface ILabelRelay
{
    /// <summary>Whether the printer's installation is connected right now (presence). When it is not, a print answers <c>printerOffline</c>.</summary>
    Task<bool> IsConnectedAsync(Guid printerId, CancellationToken cancellationToken);

    /// <summary>Rings the printer's installation with <c>{"jobId":"…"}</c>; the message carries no other data.</summary>
    Task RingJobAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken);

    /// <summary>Sends the printer's installation a command frame <c>{"commandId":"…","command":"clearQueue"}</c>.</summary>
    Task RingCommandAsync(Guid printerId, Guid commandId, CancellationToken cancellationToken);

    /// <summary>The client URL (valid 60 minutes) the printer's installation connects to, or <c>null</c> when no relay is configured.</summary>
    Task<Uri?> ConnectUrlAsync(Guid printerId, CancellationToken cancellationToken);

    /// <summary>Closes every connection of the printer's installation (after a certificate change or a delete), so the old installation is cut off at once.</summary>
    Task CloseConnectionsAsync(Guid printerId, CancellationToken cancellationToken);
}

/// <summary>No relay (<c>LabelPrinting:Relay = None</c>, or Web PubSub without an endpoint): no printer is ever connected.</summary>
public sealed class NoLabelRelay : ILabelRelay
{
    public Task<bool> IsConnectedAsync(Guid printerId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task RingJobAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RingCommandAsync(Guid printerId, Guid commandId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<Uri?> ConnectUrlAsync(Guid printerId, CancellationToken cancellationToken) => Task.FromResult<Uri?>(null);

    public Task CloseConnectionsAsync(Guid printerId, CancellationToken cancellationToken) => Task.CompletedTask;
}
