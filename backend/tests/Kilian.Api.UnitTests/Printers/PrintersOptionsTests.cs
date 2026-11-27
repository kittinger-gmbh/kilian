using Kilian.Api.Printers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>The startup refusal of <c>Printers:CredentialStore = Test</c> without the E2E test-auth switch (T021, research R3).</summary>
public sealed class PrintersOptionsTests
{
    private static ServiceProvider Services(bool testAuthEnabled, params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddPrinters(testAuthEnabled);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void CredentialStoreTest_WithoutTestAuthSwitch_RefusesStartup()
    {
        using var provider = Services(testAuthEnabled: false, ("Printers:CredentialStore", "Test"));

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PrintersOptions>>().Value);
        Assert.Contains("CredentialStore Test requires the E2E test-auth switch", string.Join(' ', error.Failures));
    }

    [Fact]
    public void CredentialStoreTest_WithTestAuthSwitch_UsesTheInMemoryStore()
    {
        using var provider = Services(testAuthEnabled: true, ("Printers:CredentialStore", "Test"));

        Assert.IsType<TestPrinterCredentials>(provider.GetRequiredService<IPrinterCredentialStore>());
    }

    [Fact]
    public void Graph_WithoutAnObjectId_FallsBackToNone()
    {
        using var provider = Services(testAuthEnabled: false);

        Assert.IsType<NoPrinterCredentials>(provider.GetRequiredService<IPrinterCredentialStore>());
    }

    [Fact]
    public void Graph_WithAnObjectId_UsesGraph()
    {
        using var provider = Services(testAuthEnabled: false, ("Printers:ConnectorApplicationObjectId", "44444444-4444-4444-4444-444444444444"));

        Assert.IsType<GraphPrinterCredentials>(provider.GetRequiredService<IPrinterCredentialStore>());
    }

    [Fact]
    public void AnObjectIdThatIsNoGuid_RefusesStartup()
    {
        using var provider = Services(testAuthEnabled: false, ("Printers:ConnectorApplicationObjectId", "nope"));

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PrintersOptions>>().Value);
    }
}
