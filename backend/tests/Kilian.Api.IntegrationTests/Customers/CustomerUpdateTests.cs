using System.Net;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>GET</c> and <c>PUT /api/customers/{id}</c> (FR-005, FR-010, FR-015, FR-042; US1-6): ETag and <c>If-Match</c> (428 missing, 412 stale
/// with the current state), the card number is not changeable by update, history with the changed fields, and the refusals of deactivated
/// and anonymised customers. Written before the endpoint (T045): these tests fail until then.
/// </summary>
public sealed class CustomerUpdateTests : IClassFixture<KilianFactory>
{
    private static int _name;

    private readonly KilianFactory _factory;

    public CustomerUpdateTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string Unique(string prefix) => $"{prefix}{Interlocked.Increment(ref _name)}";

    /// <summary>A complete update body with the given names; the other fields are filled in so that only the names are under test.</summary>
    private static string Body(string firstName = "Berta", string lastName = "Neu", string? levelId = null) =>
        JsonSerializer.Serialize(new
        {
            firstName,
            lastName,
            street = "Weg 2",
            houseNumber = "3",
            plz = "1010",
            place = "Wien",
            email = "berta@example.test",
            phone = "+43 1 000",
            discountLevelId = levelId,
        });

    private static async Task<(JsonElement Json, string ETag)> Get(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJson(response), response.Headers.ETag!.Tag);
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, string? ifMatch, string json) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, json));

    private async Task<string?> CardOf(Guid id) =>
        await Scalar<string?>(_factory, "SELECT CardEan FROM Customers WHERE Id = @id", ("@id", id));

    [Fact]
    public async Task Get_ReturnsTheCustomer_WithETag()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");

        var (json, etag) = await Get(client, id);

        Assert.Matches("^\"[0-9A-F]{16}\"$", etag);
        Assert.Equal(id, json.GetProperty("id").GetGuid());
        Assert.Equal("Anna", json.GetProperty("firstName").GetString());
        Assert.Equal(card, json.GetProperty("cardNumber").GetString());
    }

    [Fact]
    public async Task Update_WithIfMatch_ChangesTheCustomer_AndReturnsANewETag()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var (_, etag) = await Get(client, id);

        var response = await Put(client, id, etag, Body(firstName: "Berta", lastName: "Neu"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal("Berta", json.GetProperty("firstName").GetString());
        Assert.Equal("Neu Berta", json.GetProperty("displayName").GetString());
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        Assert.Equal("Berta", await Scalar<string>(_factory, "SELECT FirstName FROM Customers WHERE Id = @id", ("@id", id)));
    }

    [Fact]
    public async Task Update_WithoutIfMatch_Is428_AndChangesNothing()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");

        var response = await Put(client, id, null, Body());

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal("Anna", await Scalar<string>(_factory, "SELECT FirstName FROM Customers WHERE Id = @id", ("@id", id)));
    }

    [Fact]
    public async Task Update_StaleIfMatch_Is412_WithTheCurrentState_AndChangesNothingMore()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var (_, stale) = await Get(client, id);
        var first = await Put(client, id, stale, Body(firstName: "Berta"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var response = await Put(client, id, stale, Body(firstName: "Clara"));

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        // The body carries the current state, so that the user sees what changed in between.
        Assert.Equal("Berta", (await ReadJson(response)).GetProperty("firstName").GetString());
        Assert.Equal("Berta", await Scalar<string>(_factory, "SELECT FirstName FROM Customers WHERE Id = @id", ("@id", id)));
    }

    [Fact]
    public async Task Update_CardNumberIsNotChangeable_AndTheStoredCardStays()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var (_, etag) = await Get(client, id);
        var other = Card("77777");
        var json = JsonSerializer.Serialize(new { firstName = "Anna", lastName = "Muster", cardNumber = other });

        var response = await Put(client, id, etag, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notChangeable"], Errors(await ReadJson(response), "cardNumber"));
        Assert.Equal(card, await CardOf(id));
        Assert.Null(await CardRow(_factory, other));
    }

    [Fact]
    public async Task Update_UnknownId_Is404()
    {
        using var client = Admin();

        var response = await Put(client, Guid.NewGuid(), "\"0000000000000000\"", Body());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_ListsTheChangedFields_IncludingTheDiscountLevelSnapshot()
    {
        using var client = Admin();
        var levelName = Unique("Stammkunde ");
        var levelId = await CustomerTestData.SeedDiscountLevelAsync(_factory, 7.5m, levelName);
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var (_, etag) = await Get(client, id);

        var response = await Put(client, id, etag, Body(firstName: "Berta", levelId: levelId.ToString()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await HistoryCount(_factory, id));
        var changes = await Scalar<string>(
            _factory,
            "SELECT TOP 1 Changes FROM HistoryEntries WHERE EntityType = @type AND EntityId = @id ORDER BY OccurredAt DESC",
            ("@type", CustomerType), ("@id", id));
        Assert.Contains("firstName", changes);
        Assert.Contains("lastName", changes);
        Assert.Contains("discountLevel", changes);
        Assert.Contains(levelName, changes);
        Assert.DoesNotContain("cardNumber", changes);
    }

    [Fact]
    public async Task Update_OfADeactivatedCustomer_Is409_CustomerInactive()
    {
        using var client = Admin();
        var id = await CustomerTestData.SeedCustomerAsync(_factory, "Anna", "Muster", Card("77778"), status: CustomerStatus.Deactivated);
        var (_, etag) = await Get(client, id);

        var response = await Put(client, id, etag, Body());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerInactive", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal("Anna", await Scalar<string>(_factory, "SELECT FirstName FROM Customers WHERE Id = @id", ("@id", id)));
    }

    [Fact]
    public async Task Update_OfAnAnonymisedCustomer_Is409_CustomerAnonymised()
    {
        using var client = Admin();
        var id = await CustomerTestData.SeedCustomerAsync(_factory, status: CustomerStatus.Anonymised);
        var (_, etag) = await Get(client, id);

        var response = await Put(client, id, etag, Body());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerAnonymised", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Null(await Scalar<string?>(_factory, "SELECT FirstName FROM Customers WHERE Id = @id", ("@id", id)));
    }
}
