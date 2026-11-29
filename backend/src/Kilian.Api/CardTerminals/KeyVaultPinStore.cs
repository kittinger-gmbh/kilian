using System.Net;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Options;

namespace Kilian.Api.CardTerminals;

/// <summary>
/// The production <see cref="IPinStore"/>: one Key Vault secret <c>card-terminal-pin-{terminalId}</c> per terminal, one secret version per PIN,
/// tagged <c>state=pending</c> until the device confirmed it, then <c>state=active</c> (research R3). Authenticated with the app's managed identity.
/// </summary>
public sealed class KeyVaultPinStore : IPinStore
{
    /// <summary>The tag that tells whether a version is pending or active.</summary>
    public const string StateTag = "state";

    private readonly SecretClient _client;

    public KeyVaultPinStore(IOptions<CardTerminalsOptions> options)
        : this(new SecretClient(
            new Uri(options.Value.KeyVaultUri ?? throw new InvalidOperationException("CardTerminals:KeyVaultUri is not set.")),
            new DefaultAzureCredential()))
    {
    }

    /// <summary>Uses <paramref name="client"/>; the integration test passes one that trusts the emulator.</summary>
    public KeyVaultPinStore(SecretClient client) => _client = client;

    /// <summary>The secret name of a terminal.</summary>
    public static string SecretName(Guid terminalId) => $"card-terminal-pin-{terminalId:D}";

    /// <inheritdoc />
    public async Task<string> WritePendingAsync(Guid terminalId, string pin, CancellationToken cancellationToken = default)
    {
        var secret = new KeyVaultSecret(SecretName(terminalId), pin);
        secret.Properties.Tags[StateTag] = "pending";
        var response = await _client.SetSecretAsync(secret, cancellationToken);
        return response.Value.Properties.Version;
    }

    /// <inheritdoc />
    public async Task ActivateAsync(Guid terminalId, string version, CancellationToken cancellationToken = default)
    {
        // The properties of a version can only be obtained from the service; the PIN value is not touched by the update.
        var current = await _client.GetSecretAsync(SecretName(terminalId), version, cancellationToken);
        var properties = current.Value.Properties;
        properties.Tags[StateTag] = "active";
        await _client.UpdateSecretPropertiesAsync(properties, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string?> ReadAsync(Guid terminalId, string version, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _client.GetSecretAsync(SecretName(terminalId), version, cancellationToken);
            return response.Value.Value;
        }
        catch (RequestFailedException e) when (e.Status == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task DeleteAsync(Guid terminalId, CancellationToken cancellationToken = default)
    {
        try
        {
            // Starts the soft delete; the vault finishes it. Waiting for it is not needed.
            await _client.StartDeleteSecretAsync(SecretName(terminalId), cancellationToken);
        }
        catch (RequestFailedException e) when (e.Status == (int)HttpStatusCode.NotFound)
        {
        }
    }
}
