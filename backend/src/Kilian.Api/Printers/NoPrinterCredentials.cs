using Microsoft.Extensions.Logging;

namespace Kilian.Api.Printers;

/// <summary>The store for <c>Printers:CredentialStore = None</c> (no Graph configured): nothing is written to Entra.</summary>
public sealed class NoPrinterCredentials(ILogger<NoPrinterCredentials> logger) : IPrinterCredentialStore
{
    /// <inheritdoc />
    public Task ReplaceAllAsync(IReadOnlyList<KeyCredential> credentials, CancellationToken cancellationToken)
    {
        logger.LogWarning("No identity provider is configured (Printers:ConnectorApplicationObjectId); {Count} printer credentials were not written to Entra.", credentials.Count);
        return Task.CompletedTask;
    }
}
