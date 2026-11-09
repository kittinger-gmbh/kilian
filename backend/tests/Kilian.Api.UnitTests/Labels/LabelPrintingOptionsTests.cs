using Kilian.Api.Labels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.UnitTests.Labels;

/// <summary>
/// The startup refusal of <c>LabelPrinting:Relay = Test</c> without the E2E test-auth switch (feature 006, T043, research R12). The same
/// call runs in <c>Program.cs</c>, and <c>ValidateOnStart</c> makes a violation stop the host.
/// </summary>
public sealed class LabelPrintingOptionsTests
{
    private static ServiceProvider Services(bool testAuthEnabled, params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLabelPrintingOptions(testAuthEnabled);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void RelayTest_WithoutTestAuthSwitch_RefusesStartup()
    {
        using var provider = Services(testAuthEnabled: false, ("LabelPrinting:Relay", "Test"));

        var error = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<LabelPrintingOptions>>().Value);
        Assert.Contains("Relay Test requires the E2E test-auth switch", string.Join(' ', error.Failures));
    }

    [Fact]
    public void RelayTest_WithTestAuthSwitch_IsAccepted()
    {
        using var provider = Services(testAuthEnabled: true, ("LabelPrinting:Relay", "Test"));

        Assert.Equal(LabelRelay.Test, provider.GetRequiredService<IOptions<LabelPrintingOptions>>().Value.Relay);
    }

    [Fact]
    public void DefaultRelay_IsWebPubSub_AndNeedsNoSwitch()
    {
        using var provider = Services(testAuthEnabled: false);

        var options = provider.GetRequiredService<IOptions<LabelPrintingOptions>>().Value;
        Assert.Equal(LabelRelay.WebPubSub, options.Relay);
        Assert.Equal(LabelRelay.None, options.EffectiveRelay);
    }
}
