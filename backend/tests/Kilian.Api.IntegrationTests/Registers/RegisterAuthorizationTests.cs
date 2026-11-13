using System.Net;
using System.Text;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Registers;

/// <summary>
/// Research R1: <c>registers.view</c> for both roles, <c>registers.manage</c> for Admins only; no token → 401, missing permission → 403.
/// Written before <c>RegisterEndpoints</c> exists (T037): the register routes answer 404/405 now, so the cases below are red.
/// </summary>
public sealed class RegisterAuthorizationTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/registers";

    private static int _nextAssetNumber = 2800;

    private readonly KilianFactory _factory;

    public RegisterAuthorizationTests(KilianFactory factory) => _factory = factory;

    private static short NextAssetNumber() => (short)Interlocked.Increment(ref _nextAssetNumber);

    private static StringContent Body(object value) =>
        new(System.Text.Json.JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private async Task<Guid> SeedRegisterAsync()
    {
        var location = await PosTestData.SeedLocationAsync(_factory, $"Lager Auth {Guid.NewGuid():N}");
        var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
        return await PosTestData.SeedRegisterAsync(_factory, location, account, $"Kasse Auth {Guid.NewGuid():N}");
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task List_ByCaller_ViewPermissionForBothRoles(Caller caller, HttpStatusCode expected)
    {
        using var client = _factory.CreateClientAs(caller);

        Assert.Equal(expected, (await client.GetAsync(Url)).StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Details_ByCaller_ViewPermissionForBothRoles(Caller caller, HttpStatusCode expected)
    {
        var id = await SeedRegisterAsync();
        using var client = _factory.CreateClientAs(caller);

        Assert.Equal(expected, (await client.GetAsync($"{Url}/{id}")).StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_ByCaller_ManagePermissionForAdminsOnly(Caller caller, HttpStatusCode expected)
    {
        var location = await PosTestData.SeedLocationAsync(_factory, $"Lager Anlage {Guid.NewGuid():N}");
        var account = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
        using var client = _factory.CreateClientAs(caller);

        var response = await client.PostAsync(Url, Body(new { name = $"Kasse {Guid.NewGuid():N}", locationId = location, accountId = account }));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    public async Task ManageOperations_ByNonAdmin_AreRefused(Caller caller, HttpStatusCode expected)
    {
        var id = await SeedRegisterAsync();
        using var client = _factory.CreateClientAs(caller);

        var put = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}") { Content = Body(new { name = "Neu", locationId = Guid.NewGuid(), accountId = Guid.NewGuid() }) };
        put.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, $"{Url}/{id}");
        deleteRequest.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        var active = new HttpRequestMessage(HttpMethod.Put, $"{Url}/{id}/active") { Content = Body(new { isActive = false }) };
        active.Headers.TryAddWithoutValidation("If-Match", "\"1\"");

        Assert.Equal(expected, (await client.SendAsync(put)).StatusCode);
        Assert.Equal(expected, (await client.SendAsync(deleteRequest)).StatusCode);
        Assert.Equal(expected, (await client.SendAsync(active)).StatusCode);
        Assert.Equal(expected, (await client.GetAsync($"{Url}/{id}/history")).StatusCode);
    }

    [Fact]
    public async Task History_ForUser_IsForbiddenAndForAdmin_IsAllowed()
    {
        var id = await SeedRegisterAsync();

        using var user = _factory.CreateClientAs(Caller.User);
        using var admin = _factory.CreateClientAs(Caller.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync($"{Url}/{id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Url}/{id}/history")).StatusCode);
    }
}
