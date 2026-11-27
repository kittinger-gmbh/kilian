namespace Kilian.Api.Printers;

/// <summary>Writes the connector registration's <c>keyCredentials</c> (research R3): the desired state, always the complete list.</summary>
public interface IPrinterCredentialStore
{
    /// <summary>Replaces the whole <c>keyCredentials</c> list. Throws <see cref="PrinterCredentialStoreException"/> when the identity provider refuses.</summary>
    Task ReplaceAllAsync(IReadOnlyList<KeyCredential> credentials, CancellationToken cancellationToken);
}

/// <summary>The identity provider could not be updated; the caller rolls back and answers 503 <c>identityProviderUnavailable</c>.</summary>
public sealed class PrinterCredentialStoreException : Exception
{
    public PrinterCredentialStoreException(string message)
        : base(message)
    {
    }

    public PrinterCredentialStoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
