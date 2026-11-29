using Kilian.Api.CardTerminals;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.Pos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.SumUp;

/// <summary>Registration of the card payment integration with SumUp (research R2, R13).</summary>
public static class SumUpExtensions
{
    /// <summary>
    /// Binds <see cref="SumUpOptions"/> (validated at start) and registers <see cref="ISumUpClient"/>: the typed <see cref="SumUpClient"/>
    /// (10 s timeout), or the <see cref="FakeSumUpClient"/> when <c>SumUp:UseFake</c> is on (default: on with the E2E test-auth switch,
    /// <paramref name="testAuthEnabled"/>). The fake exists only with test auth, so it can never answer in production.
    /// </summary>
    public static IServiceCollection AddCardPayments(this IServiceCollection services, bool testAuthEnabled)
    {
        services.AddOptions<SumUpOptions>()
            .BindConfiguration(SumUpOptions.SectionName)
            .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http", "SumUp:BaseUrl must be an absolute URL.")
            .Validate(options => options.UseFake != true || testAuthEnabled, "SumUp:UseFake may only be on with the test-auth switch.")
            .ValidateOnStart();

        services.AddHttpClient<SumUpClient>((provider, client) =>
        {
            client.BaseAddress = new Uri(provider.GetRequiredService<IOptions<SumUpOptions>>().Value.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        if (testAuthEnabled)
        {
            services.AddSingleton<FakeSumUpClient>();
        }

        services.AddTransient<ISumUpClient>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<SumUpOptions>>().Value;
            return options.UseFake ?? testAuthEnabled
                ? provider.GetRequiredService<FakeSumUpClient>()
                : provider.GetRequiredService<SumUpClient>();
        });

        services.AddOptions<CardPaymentsOptions>().BindConfiguration(CardPaymentsOptions.SectionName);
        services.AddSingleton(provider => CardPaymentTiming.Resolve(provider.GetRequiredService<IOptions<CardPaymentsOptions>>().Value, testAuthEnabled));
        services.AddScoped<CardPaymentService>();
        services.AddSingleton<CardPaymentSweeper>();
        services.AddHostedService(provider => provider.GetRequiredService<CardPaymentSweeper>());
        services.AddMemoryCache();
        services.AddScoped<CardTerminalStatusService>();
        services.AddScoped<MenuLockService>();
        services.AddOptions<CardTerminalsOptions>().BindConfiguration(CardTerminalsOptions.SectionName);
        services.AddSingleton<IPinStore>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<CardTerminalsOptions>>().Value;
            return testAuthEnabled || string.Equals(options.PinStore, CardTerminalsOptions.InMemory, StringComparison.OrdinalIgnoreCase)
                ? new InMemoryPinStore()
                : ActivatorUtilities.CreateInstance<KeyVaultPinStore>(provider);
        });
        return services;
    }
}
