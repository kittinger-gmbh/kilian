using Kilian.Api.CardTerminals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.SumUp;

/// <summary>Registration of the card payment integration with SumUp (research R2, R13).</summary>
public static class SumUpExtensions
{
    /// <summary>
    /// Binds <see cref="SumUpOptions"/> (validated at start) and registers <see cref="ISumUpClient"/> as the typed <see cref="SumUpClient"/>
    /// (10 s timeout). <paramref name="testAuthEnabled"/> is the E2E test-auth switch, which selects the fake (T020).
    /// </summary>
    public static IServiceCollection AddCardPayments(this IServiceCollection services, bool testAuthEnabled)
    {
        services.AddOptions<SumUpOptions>()
            .BindConfiguration(SumUpOptions.SectionName)
            .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http", "SumUp:BaseUrl must be an absolute URL.")
            .ValidateOnStart();

        // TODO(T020): when SumUp:UseFake is on (default: on with test auth, $testAuthEnabled), register FakeSumUpClient instead. Until then the
        // real client is registered in every mode.
        services.AddHttpClient<ISumUpClient, SumUpClient>((provider, client) =>
        {
            client.BaseAddress = new Uri(provider.GetRequiredService<IOptions<SumUpOptions>>().Value.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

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
