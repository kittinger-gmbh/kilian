using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

public static class PrinterServices
{
    /// <summary>
    /// Registers the printer options and the credential store chosen by <see cref="PrintersOptions.EffectiveCredentialStore"/>.
    /// Endpoints and the other printer services are added by later tasks.
    /// </summary>
    public static IServiceCollection AddPrinters(this IServiceCollection services, bool testAuthEnabled)
    {
        services.AddPrintersOptions(testAuthEnabled);
        services.AddSingleton(new PrinterAudienceSettings(AllowRequestHost: testAuthEnabled));
        services.AddSingleton<TestPrinterCredentials>();
        services.AddSingleton<NoPrinterCredentials>();
        // Created only when Graph is the chosen store, so no DefaultAzureCredential exists in tests or without Graph.
        services.AddSingleton(provider => new GraphPrinterCredentials(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(10) },
            new DefaultAzureCredential(),
            provider.GetRequiredService<IOptions<PrintersOptions>>()));
        services.AddSingleton<IPrinterCredentialStore>(provider =>
            provider.GetRequiredService<IOptions<PrintersOptions>>().Value.EffectiveCredentialStore switch
            {
                PrinterCredentialStoreKind.Graph => provider.GetRequiredService<GraphPrinterCredentials>(),
                PrinterCredentialStoreKind.Test => provider.GetRequiredService<TestPrinterCredentials>(),
                _ => provider.GetRequiredService<NoPrinterCredentials>(),
            });
        services.AddScoped<PrinterCommandService>();
        return services;
    }
}
