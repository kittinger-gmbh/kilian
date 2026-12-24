using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Auth;

public sealed class RoleAuthorizationTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public RoleAuthorizationTests(KilianFactory factory) => _factory = factory;

    [Theory]
    [InlineData(Caller.NoRole, null, new string[0])]
    [InlineData(Caller.User, "User", new[] { "sections.customers.view", "customers.view", "customers.edit", "discountLevels.view", "sections.start.view", "sections.articles.view", "articles.view", "articles.edit", "vendors.view", "taxRates.view", "proceedsAccounts.view", "categories.view", "stockLocations.view", "movementReasons.view", "stockMovements.view", "stockMovements.edit", "labels.print", "sections.inventory.view", "inventory.view", "inventory.count", "sections.pos.view", "pos.sell", "registers.view", "printers.view", "printers.queue.clear", "cardTerminals.view" })]
    [InlineData(Caller.Admin, "Admin", new[] { "sections.customers.view", "customers.view", "customers.edit", "customers.manage", "discountLevels.view", "discountLevels.manage", "sections.start.view", "sections.articles.view", "articles.view", "articles.edit", "articles.delete", "sections.admin.view", "vendors.view", "vendors.manage", "taxRates.view", "taxRates.manage", "proceedsAccounts.view", "proceedsAccounts.manage", "categories.view", "categories.manage", "stockLocations.view", "stockLocations.manage", "movementReasons.view", "movementReasons.manage", "stockMovements.view", "stockMovements.edit", "labels.print", "sections.inventory.view", "inventory.view", "inventory.count", "inventory.manage", "sections.pos.view", "pos.sell", "registers.view", "registers.manage", "printers.view", "printers.queue.clear", "printers.manage", "cardTerminals.view", "cardTerminals.manage", "cardTerminals.pin.view", "companyProfile.manage", "fiscal.manage" })]
    public async Task Me_ReturnsRoleAndPermissions(Caller caller, string? role, string[] permissions)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        if (role is null)
        {
            Assert.Equal(JsonValueKind.Null, root.GetProperty("role").ValueKind);
        }
        else
        {
            Assert.Equal(role, root.GetProperty("role").GetString());
        }

        var actual = root.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()).Order().ToArray();
        Assert.Equal(permissions.Order().ToArray(), actual);
    }

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.NoRole)]
    public async Task AdminOnlyEndpoint_ForNonAdmin_Returns403ProblemDetails(Caller caller)
    {
        using var client = CreateClientWithAdminEndpoint(caller);

        var response = await client.GetAsync("/test-only/admin");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(403, json.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task AdminOnlyEndpoint_ForAdmin_Returns200()
    {
        using var client = CreateClientWithAdminEndpoint(Caller.Admin);

        var response = await client.GetAsync("/test-only/admin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task OtherApiRoute_ForNoRole_Returns403()
    {
        using var client = _factory.CreateClientAs(Caller.NoRole);

        var response = await client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RoleRemovedFromNewToken_TakesEffectOnNextRequest()
    {
        using var client = _factory.CreateClient();
        var withRole = _factory.Jwt.Mint(TestJwt.For(Caller.User));
        var withoutRole = _factory.Jwt.Mint(TestJwt.For(Caller.NoRole));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", withRole);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/does-not-exist")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", withoutRole);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/does-not-exist")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", withRole);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/does-not-exist")).StatusCode);
    }

    private HttpClient CreateClientWithAdminEndpoint(Caller caller)
    {
        var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IStartupFilter>(new AdminRouteStartupFilter())));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(caller)));
        return client;
    }

    private sealed class AdminRouteStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapGet("/test-only/admin", () => "ok")
                .RequireAuthorization(Permissions.AdminView));
            next(app);
        };
    }
}
