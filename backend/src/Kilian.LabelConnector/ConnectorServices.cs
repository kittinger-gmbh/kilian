using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kilian.LabelConnector;

/// <summary>Runs the job worker, the single consumer of the doorbell queue.</summary>
public sealed class JobWorkerService(JobWorker worker) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => worker.RunAsync(stoppingToken);
}

/// <summary>Runs the status reporter (every 2 s, on change and after a connect).</summary>
public sealed class StateReporterService(StateReporter reporter) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => reporter.RunAsync(stoppingToken);
}

/// <summary>Runs the doorbell listener and warns once at start when the client certificate expires within 30 days.</summary>
public sealed class DoorbellService(
    DoorbellListener listener,
    X509Certificate2 certificate,
    TimeProvider time,
    ILogger<DoorbellService> logger) : BackgroundService
{
    /// <summary>The Event Log warning is written when the certificate expires within this time.</summary>
    public static readonly TimeSpan ExpiryWarning = TimeSpan.FromDays(30);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var expires = new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        if (expires - time.GetUtcNow() <= ExpiryWarning)
        {
            logger.LogWarning("The client certificate expires on {Expiry:yyyy-MM-dd}. Renew it with install.ps1 -RenewCertificate.", expires);
        }

        return listener.RunAsync(stoppingToken);
    }
}

/// <summary>Loads the client certificate from <c>LocalMachine\My</c> by thumbprint.</summary>
public static class ConnectorCertificate
{
    public static X509Certificate2 Load(ConnectorOptions options)
    {
        using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        var found = store.Certificates.Find(X509FindType.FindByThumbprint, options.CertificateThumbprint, validOnly: false);
        if (found.Count == 0)
        {
            throw new InvalidOperationException(
                $"Connector:CertificateThumbprint: no certificate with thumbprint {options.CertificateThumbprint} in LocalMachine\\My.");
        }

        // The certificate must belong to the configured printer, else the service stops at start (contracts/connector.md, "Configuration").
        return ConnectorIdentity.SubjectMismatch(found[0].Subject, options.PrinterId) is { } mismatch
            ? throw new InvalidOperationException($"Connector:PrinterId: {mismatch}")
            : found[0];
    }
}
