using Kilian.Api.Receipts;

namespace Kilian.Api.Fiscal;

public static class FiscalServices
{
    /// <summary>
    /// Registers the fiscal services (feature 012): the cloud cashbox client and its options, the signing worker, the request lifecycle, the after-commit notifier of the
    /// recorders, the receipt print service and the automatic printer (<c>Receipts:AutoPrint</c>). With <paramref name="fakeCloud"/> (the E2E fence) the cloud cashbox is
    /// <see cref="FakeFiscalCloud"/>.
    /// </summary>
    public static IServiceCollection AddFiscal(this IServiceCollection services, bool fakeCloud = false)
    {
        services.AddOptions<FiscalCloudOptions>()
            .BindConfiguration(FiscalCloudOptions.SectionName)
            .Validate(options => !options.Enabled || FiscalCloudOptions.IsAllowedBaseUrl(options.BaseUrl) || string.IsNullOrWhiteSpace(options.BaseUrl), "Fiscal:BaseUrl must be an https URL under fiskaltrust.eu or fiskaltrust.at.")
            .ValidateOnStart();
        services.AddHttpClient<FiscalCloudClient>(client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3) });
        services.AddOptions<FiscalSigningOptions>().BindConfiguration(FiscalSigningOptions.SectionName);
        services.AddSingleton<FiscalSigningHealth>();
        services.AddSingleton<FiscalConnectionRecorder>();
        services.AddSingleton<FiscalSigningWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<FiscalSigningWorker>());
        if (fakeCloud)
        {
            FakeFiscalCloud.Register(services);
        }

        services.AddScoped<FiscalQueueProbe>();
        services.AddScoped<FiscalRequestService>();
        services.AddScoped<OutageService>();
        services.AddScoped<FiscalExportService>();
        services.AddOptions<ReceiptAutoPrintOptions>().BindConfiguration(ReceiptAutoPrintOptions.SectionName);
        services.AddSingleton<ReceiptAutoPrintQueue>();
        services.AddSingleton<FiscalNotifier>();
        services.AddScoped<ReceiptPrintService>();
        services.AddScoped<DayReportService>();
        services.AddSingleton<ReceiptAutoPrinter>();
        services.AddHostedService(provider => provider.GetRequiredService<ReceiptAutoPrinter>());
        return services;
    }
}
