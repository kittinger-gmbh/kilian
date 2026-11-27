using Kilian.Api.Printers;

namespace Kilian.Api.UnitTests.Printers;

/// <summary>
/// The audience of the printer assertion (contracts/connector.md, T041 fix): the configured public base URL, and outside test auth no
/// fallback to the request host, so a misconfigured host refuses every connector call instead of accepting a foreign audience.
/// </summary>
public sealed class PrinterAudienceTests
{
    private const string RequestRoot = "https://request.invalid";

    [Fact]
    public void ConfiguredBaseUrl_IsTheAudience_WhateverTheRequestHost()
    {
        var audience = PrinterAudience.Resolve("https://kilian.test", allowRequestHost: false, RequestRoot);

        Assert.Equal(new Uri("https://kilian.test/api/printer-connector"), audience);
    }

    [Fact]
    public void ConfiguredBaseUrl_KeepsOnlyTheAuthority()
    {
        var audience = PrinterAudience.Resolve("https://kilian.test/some/path/", allowRequestHost: false, RequestRoot);

        Assert.Equal(new Uri("https://kilian.test/api/printer-connector"), audience);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyBaseUrl_OutsideTestAuth_HasNoAudience(string? publicBaseUrl)
    {
        Assert.Null(PrinterAudience.Resolve(publicBaseUrl, allowRequestHost: false, RequestRoot));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void EmptyBaseUrl_WithTestAuth_FallsBackToTheRequestHost(string? publicBaseUrl)
    {
        var audience = PrinterAudience.Resolve(publicBaseUrl, allowRequestHost: true, RequestRoot);

        Assert.Equal(new Uri("https://request.invalid/api/printer-connector"), audience);
    }
}
