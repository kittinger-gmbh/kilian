using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// 401/403 matrix of the customer endpoints (feature 015, FR-049, research R8): no token is 401; a role without the permission is 403;
/// User and Admin may view, create and edit (<c>customers.view</c>, <c>customers.edit</c>). Written before the endpoints (T045, T046): the
/// routes do not exist yet, so the allowed cases fail with 404 for now.
/// </summary>
public sealed class CustomerAuthorizationTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public CustomerAuthorizationTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private static HttpClient Client(KilianFactory factory, Caller caller) => factory.CreateClientAs(caller);

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Query_NeedsCustomersView(Caller caller, HttpStatusCode expected)
    {
        using var client = Client(_factory, caller);

        var response = await client.PostAsJsonAsync("/api/customers/query", new { name = "Nobody" });

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Get_NeedsCustomersView(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        using var client = Client(_factory, caller);

        var response = await client.GetAsync($"{Url}/{id}");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task Create_NeedsCustomersEdit(Caller caller, HttpStatusCode expected)
    {
        using var client = Client(_factory, caller);

        var response = await client.PostAsJsonAsync(Url, new { firstName = "Anna", lastName = "Muster" });

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Update_NeedsCustomersEdit(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        using var admin = Client(_factory, Caller.Admin);
        // Without a current ETag the refused callers are still judged by their permission first (401/403 before 428).
        var etag = (await admin.GetAsync($"{Url}/{id}")).Headers.ETag?.Tag;
        using var client = Client(_factory, caller);

        var response = await client.SendAsync(Request(
            HttpMethod.Put,
            $"{Url}/{id}",
            etag,
            "{\"firstName\":\"Berta\",\"lastName\":\"Muster\",\"discountLevelId\":null}"));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Duplicates_NeedsCustomersEdit(Caller caller, HttpStatusCode expected)
    {
        using var client = Client(_factory, caller);

        var response = await client.PostAsJsonAsync($"{Url}/duplicates", new { firstName = "Anna", lastName = "Muster", plz = "6020", place = "Innsbruck" });

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ReadResponses_CarryNoETagForRefusedCallers()
    {
        // A refused caller learns nothing: no body, no ETag (the 401/403 bodies are problem details only).
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        using var client = Client(_factory, Caller.NoRole);

        var response = await client.GetAsync($"{Url}/{id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain("Muster", await response.Content.ReadAsStringAsync());
    }
}
