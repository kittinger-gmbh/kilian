using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;

namespace Kilian.LabelConnector;

/// <summary>Host wiring that needs Windows: service lifetime, Event Log, the certificate store and the spooler.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsHost
{
    public static IRawPrinter CreatePrinter(string printerName) => new WinspoolRawPrinter(printerName);

    public static void Configure(HostApplicationBuilder builder)
    {
        // One Windows service per printer (research R9): the name carries the printer id, the Event Log source is shared and every entry names the printer.
        var printerId = builder.Configuration[$"{ConnectorOptions.SectionName}:PrinterId"];
        builder.Services.AddWindowsService(options => options.ServiceName = ConnectorNames.ServiceName(printerId));
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.AddProvider(new PrinterScopedLoggerProvider(
            new EventLogLoggerProvider(new EventLogSettings { SourceName = ConnectorNames.EventLogSource }),
            Guid.TryParse(printerId, out var id) ? id.ToString("D") : "unbekannt"));

        var services = builder.Services;
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<PrinterProfile>>().Value);
        services.AddSingleton(provider => ConnectorCertificate.Load(provider.GetRequiredService<IOptions<ConnectorOptions>>().Value));
        services.AddSingleton<TokenCredential>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ConnectorOptions>>().Value;
            return new ClientCertificateCredential(options.TenantId, options.ClientId, provider.GetRequiredService<X509Certificate2>());
        });
        services.AddSingleton<HttpClient>(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        services.AddSingleton<PrinterAssertionSigner>();
        services.AddSingleton<KilianClient>();
        services.AddSingleton<IKilianStateClient>(provider => provider.GetRequiredService<KilianClient>());
        services.AddSingleton<StateReporter>();
        services.AddSingleton<IStateReporter>(provider => provider.GetRequiredService<StateReporter>());
        services.AddSingleton<IKilianJobClient>(provider => provider.GetRequiredService<KilianClient>());
        services.AddSingleton<IRawPrinter>(provider => new WinspoolRawPrinter(provider.GetRequiredService<IOptions<ConnectorOptions>>().Value.PrinterName));
        services.AddSingleton<IReceiptEncoder, UnimplementedReceiptEncoder>();
        services.AddSingleton<JobWorker>();
        services.AddSingleton<IJobDoorbell>(provider => provider.GetRequiredService<JobWorker>());
        services.AddSingleton<INegotiator>(provider => provider.GetRequiredService<KilianClient>());
        services.AddSingleton<IDoorbellTransport, WebSocketDoorbellTransport>();
        services.AddSingleton<DoorbellListener>();
        services.AddHostedService<JobWorkerService>();
        services.AddHostedService<DoorbellService>();
        services.AddHostedService<StateReporterService>();
    }
}
