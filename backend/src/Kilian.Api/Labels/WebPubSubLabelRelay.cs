using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging.WebPubSub;

namespace Kilian.Api.Labels;

/// <summary>
/// The production relay (research R2): Azure Web PubSub, authenticated with the app's managed identity (<see cref="DefaultAzureCredential"/>).
/// The connector connects as user <see cref="ConnectorUserId"/>; the doorbell is a JSON text message to that user. It is exercised only
/// by deployment checks; the doorbell JSON is unit-tested.
/// </summary>
public sealed class WebPubSubLabelRelay : ILabelRelay
{
    /// <summary>The Web PubSub user id of the connector.</summary>
    public const string ConnectorUserId = "label-connector";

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

    public async Task<bool> IsConnectorOnlineAsync(CancellationToken cancellationToken)
    {
        Response<bool> exists = await _client.UserExistsAsync(ConnectorUserId, new RequestContext { CancellationToken = cancellationToken });
        return exists.Value;
    }

    public async Task RingAsync(Guid jobId, CancellationToken cancellationToken) =>
        await _client.SendToUserAsync(
            ConnectorUserId,
            RequestContent.Create(BinaryData.FromString(Doorbell(jobId))),
            ContentType.ApplicationJson,
            new RequestContext { CancellationToken = cancellationToken });

    public async Task<Uri?> ConnectUrlAsync(CancellationToken cancellationToken) =>
        await _client.GetClientAccessUriAsync(ClientUrlLifetime, ConnectorUserId, cancellationToken: cancellationToken);
}
