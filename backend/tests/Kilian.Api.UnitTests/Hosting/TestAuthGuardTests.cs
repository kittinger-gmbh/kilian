using System.IdentityModel.Tokens.Jwt;
using Kilian.Api.Hosting.TestAuth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.UnitTests.Hosting;

public sealed class TestAuthGuardTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();

    [Fact]
    public void Throws_WhenTestAuthEnabledInsideContainerApps()
    {
        var config = Config(("Testing:EnableTestAuth", "true"), ("CONTAINER_APP_NAME", "kilian"));

        Assert.Throws<InvalidOperationException>(() => TestAuthGuard.Validate(config, "E2E"));
    }

    [Theory]
    [InlineData("E2E", null)]
    [InlineData("Production", "true")]
    [InlineData("E2E", "true")]
    public void Throws_WhenEitherSwitchIsSetInsideContainerApps(string environment, string? enable)
    {
        var values = new List<(string, string)> { ("CONTAINER_APP_NAME", "kilian") };
        if (enable is not null)
        {
            values.Add(("Testing:EnableTestAuth", enable));
        }

        Assert.Throws<InvalidOperationException>(() => TestAuthGuard.Validate(Config(values.ToArray()), environment));
    }

    [Fact]
    public void DoesNotThrow_InContainerAppsWithNeitherSwitch()
    {
        var config = Config(("CONTAINER_APP_NAME", "kilian"));

        Assert.False(TestAuthGuard.Validate(config, "Production"));
    }

    [Theory]
    [InlineData("E2E", "true", true)]
    [InlineData("E2E", null, false)]
    [InlineData("Development", "true", false)]
    [InlineData("Production", null, false)]
    public void IsEnabled_OnlyForE2EWithSwitch_OutsideContainerApps(string environment, string? enable, bool expected)
    {
        var config = enable is null ? Config() : Config(("Testing:EnableTestAuth", enable));

        Assert.Equal(expected, TestAuthGuard.Validate(config, environment));
    }

    [Fact]
    public void ProductionConfiguration_RejectsTokenSignedWithTestKey()
    {
        var config = Config();
        var services = new ServiceCollection();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme);
        var enabled = TestAuthExtensions.AddTestAuth(services, config, "Production");
        using var provider = services.BuildServiceProvider();

        Assert.False(enabled);
        Assert.Null(provider.GetService<TestAuthSigningKey>());

        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        var testKey = new TestAuthSigningKey();
        var token = new TestTokenIssuer(testKey).Issue("admin", "22222222-2222-2222-2222-222222222222", "33333333-3333-3333-3333-333333333333");
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            IssuerSigningKeys = options.TokenValidationParameters.IssuerSigningKeys,
            IssuerSigningKey = options.TokenValidationParameters.IssuerSigningKey,
        };

        Assert.ThrowsAny<SecurityTokenException>(() => new JwtSecurityTokenHandler().ValidateToken(token, parameters, out _));
    }
}
