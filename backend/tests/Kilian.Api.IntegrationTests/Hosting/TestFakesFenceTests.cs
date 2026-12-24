using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Hosting;

/// <summary>
/// The fakes of feature 012 (T019) live behind the E2E fence of research R15: the fake fiskaltrust cloud cashbox and the receipt prints of the fake
/// printer connector are neither registered nor routed outside <c>E2E</c> with <c>Testing__EnableTestAuth=true</c>.
/// </summary>
public sealed class TestFakesFenceTests
{
    private static KilianFactory Create(string environment, string? enableTestAuth) =>
        new(environment, new Dictionary<string, string?> { ["Testing:EnableTestAuth"] = enableTestAuth });

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Theory]
    [InlineData("E2E", null)]
    [InlineData("E2E", "false")]
    [InlineData("Development", "true")]
    [InlineData("Production", "true")]
    [InlineData("Production", null)]
    public async Task Fakes_AreNotRegisteredNorRouted_OutsideTheFence(string environment, string? enable)
    {
        using var factory = Create(environment, enable);
        // An admin token: an anonymous caller would be stopped by the fallback policy (401) before routing matters.
        using var client = factory.CreateClientAs(Caller.Admin);
        var printerId = Guid.NewGuid();

        Assert.Null(factory.Services.GetService<FakeFiscalCloud>());
        Assert.Null(factory.Services.GetService<FakeLabelConnector>());

        using var getCloud = await client.GetAsync("/api/test/fiscal-cloud");
        using var putCloud = await client.PutAsync("/api/test/fiscal-cloud", Json("""{"mode":"unreachable"}"""));
        using var prints = await client.GetAsync($"/api/test/printers/{printerId:D}/prints");
        using var fake = await client.PostAsync($"/api/test/printers/{printerId:D}/fake", Json("""{"connected":true}"""));

        Assert.Equal(HttpStatusCode.NotFound, getCloud.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, putCloud.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, prints.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, fake.StatusCode);
    }

    [Fact]
    public async Task TheMiddlewareStandIn_IsGone_AlsoInsideTheFence()
    {
        using var factory = Create("E2E", "true");
        using var client = factory.CreateClientAs(Caller.Admin);

        using var get = await client.GetAsync("/api/test/middleware");
        using var put = await client.PutAsync("/api/test/middleware", Json("""{"connected":false}"""));
        using var certificate = await client.PostAsync("/api/test/middleware/certificate", Json("{}"));

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, certificate.StatusCode);
    }

    [Fact]
    public async Task FiscalCloud_InTheFence_IsReadableAndSwitchable_AndTheFakeIsTheHandlerOfTheClient()
    {
        using var factory = Create("E2E", "true");
        using var client = factory.CreateClient();
        var cloud = factory.Services.GetRequiredService<FakeFiscalCloud>();

        using var initial = await client.GetAsync("/api/test/fiscal-cloud");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        using (var json = JsonDocument.Parse(await initial.Content.ReadAsStringAsync()))
        {
            Assert.Equal("ok", json.RootElement.GetProperty("mode").GetString());
        }

        foreach (var (name, expected) in new[]
        {
            ("deviceFailed", FakeFiscalCloudMode.DeviceFailed),
            ("unreachable", FakeFiscalCloudMode.Unreachable),
            ("credentialsRejected", FakeFiscalCloudMode.CredentialsRejected),
            ("ok", FakeFiscalCloudMode.Ok),
        })
        {
            using var put = await client.PutAsync("/api/test/fiscal-cloud", Json("{\"mode\":\"" + name + "\"}"));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal(expected, cloud.Mode);
        }

        // The client of the app talks to the fake with the fake's credentials (and nothing else is configured there).
        using var scope = factory.Services.CreateScope();
        var echo = await scope.ServiceProvider.GetRequiredService<FiscalCloudClient>().EchoAsync(CancellationToken.None);
        Assert.Equal(200, echo.StatusCode);
        Assert.Contains(cloud.Calls, call => call.Path == "echo");
    }

    [Theory]
    [InlineData("""{"mode":"broken"}""")]
    [InlineData("""{"mode":3}""")]
    public async Task FiscalCloud_UnknownMode_Returns400(string body)
    {
        using var factory = Create("E2E", "true");
        using var client = factory.CreateClient();

        using var response = await client.PutAsync("/api/test/fiscal-cloud", Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(FakeFiscalCloudMode.Ok, factory.Services.GetRequiredService<FakeFiscalCloud>().Mode);
    }
}
