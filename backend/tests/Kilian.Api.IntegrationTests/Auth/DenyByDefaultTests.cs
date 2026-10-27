using System.Net;
using System.Net.Http.Headers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Auth;

public sealed class DenyByDefaultTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public DenyByDefaultTests(KilianFactory factory) => _factory = factory;

    [Fact]
    public async Task UndefinedApiRoute_Anonymous_Returns401()
    {
        using var client = _factory.CreateClientAs(Caller.Anonymous);

        var response = await client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UndefinedApiRoute_Authenticated_Returns404()
    {
        using var client = _factory.CreateClientAs(Caller.User);

        var response = await client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task RouteWithoutExplicitAuthorization_Anonymous_Returns401()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IStartupFilter>(new UnprotectedRouteStartupFilter())));
        using var anonymous = factory.CreateClient();
        using var signedIn = factory.CreateClient();
        signedIn.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.User)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/test-only/unprotected")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/test-only/unprotected")).StatusCode);
    }

    [Theory]
    [InlineData("/app-config.json")]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/assets/app-abc123.js")]
    [InlineData("/some/spa/route")]
    public async Task PublicPaths_StayAnonymous(string path)
    {
        using var client = _factory.CreateClientAs(Caller.Anonymous);

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class UnprotectedRouteStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapGet("/test-only/unprotected", () => "ok"));
            next(app);
        };
    }
}
