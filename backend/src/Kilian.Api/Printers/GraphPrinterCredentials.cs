using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

/// <summary>
/// Writes the <c>keyCredentials</c> of the connector registration with <c>PATCH https://graph.microsoft.com/v1.0/applications/{objectId}</c>
/// (research R3). Plain <see cref="HttpClient"/>, no Graph SDK. The token comes from the managed identity.
/// </summary>
public sealed class GraphPrinterCredentials(HttpClient http, TokenCredential credential, IOptions<PrintersOptions> options) : IPrinterCredentialStore
{
    private static readonly string[] Scopes = ["https://graph.microsoft.com/.default"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task ReplaceAllAsync(IReadOnlyList<KeyCredential> credentials, CancellationToken cancellationToken)
    {
        var objectId = options.Value.ConnectorApplicationObjectId;
        if (string.IsNullOrWhiteSpace(objectId))
        {
            throw new PrinterCredentialStoreException("Printers:ConnectorApplicationObjectId is not set.");
        }

        try
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext(Scopes), cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"https://graph.microsoft.com/v1.0/applications/{Uri.EscapeDataString(objectId)}")
            {
                Content = JsonContent.Create(new { keyCredentials = credentials }, options: JsonOptions),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);

            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new PrinterCredentialStoreException($"Microsoft Graph answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            }
        }
        catch (Exception exception) when (
            exception is HttpRequestException or AuthenticationFailedException or CredentialUnavailableException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new PrinterCredentialStoreException("Microsoft Graph could not be reached.", exception);
        }
    }
}
