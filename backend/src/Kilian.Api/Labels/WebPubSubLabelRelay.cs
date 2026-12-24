using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging.WebPubSub;

namespace Kilian.Api.Labels;

/// <summary>
/// The production relay (research R2): Azure Web PubSub, authenticated with the app's managed identity (<see cref="DefaultAzureCredential"/>).
/// Each printer's installation connects as user <see cref="UserIdOf"/>; the doorbell is a JSON text message to that user. It is exercised only
/// by deployment checks; the doorbell JSON is unit-tested.
/// </summary>
public sealed class WebPubSubLabelRelay : ILabelRelay
{
    /// <summary>How long the client URL is valid.</summary>
    public static readonly TimeSpan ClientUrlLifetime = TimeSpan.FromMinutes(60);

    private readonly WebPubSubServiceClient _client;

    public WebPubSubLabelRelay(LabelPrintingOptions options)
        : this(new WebPubSubServiceClient(new Uri(options.WebPubSubEndpoint!), options.Hub, new DefaultAzureCredential()))
    {
    }

    public WebPubSubLabelRelay(WebPubSubServiceClient client) => _client = client;

    /// <summary>The doorbell message: <c>{"jobId":"…"}</c> and nothing else.</summary>
    public static string Doorbell(Guid jobId) => $"{{\"jobId\":\"{jobId:D}\"}}";

    /// <summary>The Web PubSub user of one printer's installation: <c>printer-&lt;id&gt;</c> (research R5).</summary>
    public static string UserIdOf(Guid printerId) => $"printer-{printerId:D}";

    /// <summary>The clear-queue command frame: <c>{"commandId":"…","command":"clearQueue"}</c>.</summary>
    public static string CommandFrame(Guid commandId) => $"{{\"commandId\":\"{commandId:D}\",\"command\":\"clearQueue\"}}";

    public async Task<bool> IsConnectedAsync(Guid printerId, CancellationToken cancellationToken)
    {
        Response<bool> exists = await _client.UserExistsAsync(UserIdOf(printerId), new RequestContext { CancellationToken = cancellationToken });
        return exists.Value;
    }

    public async Task RingJobAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken) =>
        await SendAsync(printerId, Doorbell(jobId), cancellationToken);

    public async Task RingCommandAsync(Guid printerId, Guid commandId, CancellationToken cancellationToken) =>
        await SendAsync(printerId, CommandFrame(commandId), cancellationToken);

    public async Task<Uri?> ConnectUrlAsync(Guid printerId, CancellationToken cancellationToken) =>
        await _client.GetClientAccessUriAsync(ClientUrlLifetime, UserIdOf(printerId), cancellationToken: cancellationToken);

    public async Task CloseConnectionsAsync(Guid printerId, CancellationToken cancellationToken) =>
        await _client.CloseUserConnectionsAsync(UserIdOf(printerId), excluded: null, reason: null, context: new RequestContext { CancellationToken = cancellationToken });

    private async Task SendAsync(Guid printerId, string json, CancellationToken cancellationToken) =>
        await SendToUserAsync(UserIdOf(printerId), json, cancellationToken);

    private async Task SendToUserAsync(string userId, string json, CancellationToken cancellationToken) =>
        await _client.SendToUserAsync(
            userId,
            RequestContent.Create(BinaryData.FromString(json)),
            ContentType.ApplicationJson,
            new RequestContext { CancellationToken = cancellationToken });
}
