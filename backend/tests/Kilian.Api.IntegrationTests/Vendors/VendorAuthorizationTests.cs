using System.Net;
using System.Net.Http.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>
/// 401/403 matrix for the vendor endpoints (research R9, R12). Users may read vendors but not change them.
/// Later stories add a row set for their endpoints.
/// </summary>
public sealed class VendorAuthorizationTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";

    private readonly KilianFactory _factory;

    public VendorAuthorizationTests(KilianFactory factory) => _factory = factory;

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        var response = await client.GetAsync(Url);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);
        var body = new { name = $"Authorization {caller} {Guid.NewGuid():N}", calculationFactor = 2.5 };

        var response = await client.PostAsJsonAsync(Url, body);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.NoRole)]
    public async Task Create_ByRefusedCaller_SavesNothing(Caller caller)
    {
        using var client = _factory.CreateClientAs(caller);
        var name = $"Refused {caller} {Guid.NewGuid():N}";

        await client.PostAsJsonAsync(Url, new { name, calculationFactor = 2.5 });

        using var admin = _factory.CreateClientAs(Caller.Admin);
        var list = await admin.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.DoesNotContain(name, await list.Content.ReadAsStringAsync());
    }
}
