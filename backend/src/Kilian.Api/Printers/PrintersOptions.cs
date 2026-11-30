using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

/// <summary>Where the connector registration's <c>keyCredentials</c> are written (research R3).</summary>
public enum PrinterCredentialStoreKind
{
    /// <summary>Microsoft Graph, with the managed identity of KILIAN.</summary>
    Graph,

    /// <summary>In-memory test store. Refused at startup unless the E2E test-auth switch is on.</summary>
    Test,

    /// <summary>No identity provider: certificates are kept in the database only and nothing is written to Entra.</summary>
    None,
}

/// <summary>Printer settings from the <c>Printers</c> configuration section (env vars <c>Printers__*</c>).</summary>
public sealed class PrintersOptions
{
    public const string SectionName = "Printers";

    /// <summary>The object id of the connector app registration (<c>Printers__ConnectorApplicationObjectId</c>, output of <c>identity.bicep</c>).</summary>
    public string? ConnectorApplicationObjectId { get; set; }

    public PrinterCredentialStoreKind CredentialStore { get; set; } = PrinterCredentialStoreKind.Graph;

    /// <summary>The Entra tenant id, shown in the install command.</summary>
    public string? TenantId { get; set; }

    /// <summary>The client id of the connector app registration, shown in the install command.</summary>
    public string? ConnectorClientId { get; set; }

    /// <summary>The client id of KILIAN's own app registration, shown in the install command.</summary>
    public string? KilianClientId { get; set; }

    /// <summary>The public base URL of KILIAN (<c>https://…</c>), shown in the install command and used as the assertion audience.</summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>How long a clear-queue request waits for the connector's result before it answers <c>unknown</c> (research R6; <c>Printers__QueueClearTimeout</c>).</summary>
    public TimeSpan QueueClearTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The store that is actually used: <see cref="PrinterCredentialStoreKind.Graph"/> without an object id is <see cref="PrinterCredentialStoreKind.None"/>.</summary>
    public PrinterCredentialStoreKind EffectiveCredentialStore =>
        CredentialStore == PrinterCredentialStoreKind.Graph && string.IsNullOrWhiteSpace(ConnectorApplicationObjectId)
            ? PrinterCredentialStoreKind.None
            : CredentialStore;
}

public static class PrintersOptionsExtensions
{
    /// <summary>
    /// Binds <see cref="PrintersOptions"/> and validates them at startup. <c>CredentialStore = Test</c> is refused unless the E2E test-auth
    /// switch is on (<paramref name="testAuthEnabled"/>), as for <see cref="Labels.LabelPrintingOptions"/>.
    /// </summary>
    public static IServiceCollection AddPrintersOptions(this IServiceCollection services, bool testAuthEnabled)
    {
        services.AddOptions<PrintersOptions>()
            .BindConfiguration(PrintersOptions.SectionName)
            .Validate(
                options => options.CredentialStore != PrinterCredentialStoreKind.Test || testAuthEnabled,
                "Printers:CredentialStore Test requires the E2E test-auth switch (Testing__EnableTestAuth and ASPNETCORE_ENVIRONMENT=E2E).")
            .Validate(options => options.QueueClearTimeout > TimeSpan.Zero, "Printers:QueueClearTimeout must be positive.")
            .Validate(options => IsGuidOrEmpty(options.ConnectorApplicationObjectId), "Printers:ConnectorApplicationObjectId must be a GUID.")
            .Validate(options => IsGuidOrEmpty(options.TenantId), "Printers:TenantId must be a GUID.")
            .Validate(options => IsGuidOrEmpty(options.ConnectorClientId), "Printers:ConnectorClientId must be a GUID.")
            .Validate(options => IsGuidOrEmpty(options.KilianClientId), "Printers:KilianClientId must be a GUID.")
            .Validate(
                options => string.IsNullOrWhiteSpace(options.PublicBaseUrl)
                    || (Uri.TryCreate(options.PublicBaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"),
                "Printers:PublicBaseUrl must be an absolute URL.")
            .ValidateOnStart();
        return services;
    }

    private static bool IsGuidOrEmpty(string? value) => string.IsNullOrWhiteSpace(value) || Guid.TryParse(value, out _);
}
