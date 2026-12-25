using Kilian.Api.Fiscal;
using Microsoft.Extensions.Configuration;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>The cloud cashbox settings (feature 012, T127; spec FR-008; research R26): off when not set, the Fiscal__* names, the allowed base URLs, redaction.</summary>
public sealed class FiscalCloudOptionsTests
{
    private static FiscalCloudOptions Bind(Dictionary<string, string?> settings)
    {
        var options = new FiscalCloudOptions();
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build().GetSection(FiscalCloudOptions.SectionName).Bind(options);
        return options;
    }

    private static Dictionary<string, string?> Complete() => new()
    {
        ["Fiscal:Enabled"] = "true",
        ["Fiscal:BaseUrl"] = "https://possystem-api-sandbox.fiskaltrust.eu/v2",
        ["Fiscal:PosSystemId"] = "00000000-0000-0000-0000-0000000000f1",
        ["Fiscal:CashBoxId"] = "00000000-0000-0000-0000-00000000cb01",
        ["Fiscal:AccessToken"] = "token",
    };

    [Fact]
    public void WithoutAnySetting_SigningIsDisabled_AndNotConfigured()
    {
        var options = Bind([]);

        Assert.False(options.Enabled);
        Assert.False(options.IsConfigured);
    }

    [Fact]
    public void WithEveryValue_AndEnabled_IsConfigured()
    {
        Assert.True(Bind(Complete()).IsConfigured);
    }

    [Theory]
    [InlineData("Fiscal:Enabled")]
    [InlineData("Fiscal:BaseUrl")]
    [InlineData("Fiscal:PosSystemId")]
    [InlineData("Fiscal:CashBoxId")]
    [InlineData("Fiscal:AccessToken")]
    public void AMissingValue_MeansNotConfigured(string missing)
    {
        var settings = Complete();
        settings.Remove(missing);

        Assert.False(Bind(settings).IsConfigured);
    }

    [Fact]
    public void ABlankSecret_MeansNotConfigured()
    {
        var settings = Complete();
        settings["Fiscal:AccessToken"] = "  ";

        Assert.False(Bind(settings).IsConfigured);
    }

    [Theory]
    [InlineData("https://possystem-api-sandbox.fiskaltrust.eu/v2", true)]
    [InlineData("https://possystem-api.fiskaltrust.at/v2", true)]
    [InlineData("https://fiskaltrust.eu/v2", true)]
    [InlineData("http://possystem-api.fiskaltrust.eu/v2", false)]
    [InlineData("https://possystem-api.fiskaltrust.eu.evil.example/v2", false)]
    [InlineData("https://evilfiskaltrust.eu/v2", false)]
    [InlineData("https://example.com", false)]
    [InlineData("not a url", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyHttpsUnderFiskaltrustIsAllowed(string? url, bool allowed)
    {
        Assert.Equal(allowed, FiscalCloudOptions.IsAllowedBaseUrl(url));
    }

    [Fact]
    public void ToString_NeverShowsASecret()
    {
        var options = Bind(Complete());

        var text = options.ToString();

        Assert.DoesNotContain("token", text);
        Assert.DoesNotContain("cb01", text);
        Assert.DoesNotContain("fiskaltrust.eu", text);
    }
}
