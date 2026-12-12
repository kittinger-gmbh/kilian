using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>PUT /api/customers/{id}/active</c> (FR-042, US5-1): deactivate and reactivate with <c>If-Match</c>; a deactivated customer is hidden from
/// the list unless <c>includeInactive</c>, absent from the till search and refused at the till (<c>customerInactive</c>); an anonymised one
/// cannot be reactivated or deactivated again (<c>customerAnonymised</c>). Written before the endpoint (T100): these tests fail until then.
/// </summary>
public sealed class CustomerActiveTests : IClassFixture<KilianFactory>
{
    private const string HistoryDeactivated = "2";
    private static int _name;

    private readonly KilianFactory _factory;

    public CustomerActiveTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string Unique(string prefix) => $"{prefix}{Interlocked.Increment(ref _name)}x{Guid.NewGuid():N}";

    private static string Active(bool active) => JsonSerializer.Serialize(new { active });

    private static Task<HttpResponseMessage> PutActive(HttpClient client, Guid id, string? ifMatch, bool active) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", ifMatch, Active(active)));

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private static async Task<JsonElement> Refused(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ReadJson(response);
    }

    private async Task<byte> StatusOf(Guid id) =>
        await Scalar<byte>(_factory, "SELECT Status FROM Customers WHERE Id = @id", ("@id", id));

    private async Task<int> HistoryOfEvent(Guid id, string historyEvent) =>
        await Scalar<int>(
            _factory,
            $"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {CustomerType} AND EntityId = @id AND Event = {historyEvent}",
            ("@id", id));

    private static async Task<IReadOnlyList<JsonElement>> Items(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        return json.GetProperty("items").EnumerateArray().ToList();
    }

    [Fact]
    public async Task Deactivate_WithIfMatch_SetsTheStatus_AndWritesOneHistoryEntry()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var etag = await ETagOf(client, id);

        var response = await PutActive(client, id, etag, active: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal("deactivated", json.GetProperty("status").GetString());
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        Assert.Equal((byte)CustomerStatus.Deactivated, await StatusOf(id));
        Assert.Equal(1, await HistoryOfEvent(id, HistoryDeactivated));
    }

    [Fact]
    public async Task Reactivate_WithIfMatch_SetsTheStatusBack_AndWritesHistory()
    {
        using var client = Admin();
        var id = await CustomerTestData.SeedCustomerAsync(_factory, "Anna", "Muster", NextSeededCard(), status: CustomerStatus.Deactivated);
        var etag = await ETagOf(client, id);

        var response = await PutActive(client, id, etag, active: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("active", (await ReadJson(response)).GetProperty("status").GetString());
        Assert.Equal((byte)CustomerStatus.Active, await StatusOf(id));
        Assert.Equal(1, await HistoryOfEvent(id, "3")); // Reactivated
    }

    [Fact]
    public async Task SetActive_WithoutIfMatch_Is428_AndChangesNothing()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");

        var response = await PutActive(client, id, null, active: false);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal((byte)CustomerStatus.Active, await StatusOf(id));
    }

    [Fact]
    public async Task SetActive_StaleIfMatch_Is412_AndChangesNothing()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var stale = await ETagOf(client, id);
        Assert.Equal(HttpStatusCode.OK, (await PutActive(client, id, stale, active: false)).StatusCode);

        var response = await PutActive(client, id, stale, active: true);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal((byte)CustomerStatus.Deactivated, await StatusOf(id));
    }

    [Fact]
    public async Task Deactivated_IsHiddenFromTheList_UnlessIncludeInactive()
    {
        using var client = Admin();
        var tag = Unique("Liste");
        var (id, _) = await SeedWithCard(_factory, "Anna", tag, status: CustomerStatus.Deactivated);

        var hidden = await Items(await client.PostAsJsonAsync($"{Url}/query", new { name = tag }));
        Assert.DoesNotContain(hidden, item => item.GetProperty("id").GetGuid() == id);

        var shown = await Items(await client.PostAsJsonAsync($"{Url}/query", new { name = tag, includeInactive = true }));
        var row = Assert.Single(shown, item => item.GetProperty("id").GetGuid() == id);
        Assert.Equal("deactivated", row.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Deactivated_IsAbsentFromTheTillSearch()
    {
        using var client = Admin();
        var tag = Unique("Kasse");
        await SeedWithCard(_factory, "Anna", tag, status: CustomerStatus.Deactivated);

        var response = await client.PostAsJsonAsync($"{Url}/search", new { term = tag });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await ReadJson(response)).EnumerateArray());
    }

    [Fact]
    public async Task Deactivated_CardLookupIsRefused_WithCustomerInactive_AndTheDisplayName()
    {
        using var client = Admin();
        var tag = Unique("Karte");
        var (_, card) = await SeedWithCard(_factory, "Anna", tag, status: CustomerStatus.Deactivated);

        var problem = await Refused(await client.PostAsJsonAsync($"{Url}/card-lookup", new { cardNumber = card }), HttpStatusCode.Conflict);

        Assert.Equal("customerInactive", problem.GetProperty("code").GetString());
        Assert.Equal($"{tag} Anna", problem.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Anonymised_CannotBeReactivated_NorDeactivatedAgain()
    {
        using var client = Admin();
        var id = await CustomerTestData.SeedCustomerAsync(_factory, status: CustomerStatus.Anonymised);
        var etag = await ETagOf(client, id);

        var reactivated = await Refused(await PutActive(client, id, etag, active: true), HttpStatusCode.Conflict);
        var deactivated = await Refused(await PutActive(client, id, etag, active: false), HttpStatusCode.Conflict);

        Assert.Equal("customerAnonymised", reactivated.GetProperty("code").GetString());
        Assert.Equal("customerAnonymised", deactivated.GetProperty("code").GetString());
        Assert.Equal((byte)CustomerStatus.Anonymised, await StatusOf(id));
    }

    [Fact]
    public async Task Anonymised_CannotBeEdited()
    {
        using var client = Admin();
        var id = await CustomerTestData.SeedCustomerAsync(_factory, status: CustomerStatus.Anonymised);
        var etag = await ETagOf(client, id);
        var body = JsonSerializer.Serialize(new { firstName = "Berta", lastName = "Neu", plz = "1010", place = "Wien" });

        var problem = await Refused(
            await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", etag, body)),
            HttpStatusCode.Conflict);

        Assert.Equal("customerAnonymised", problem.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task SetActive_NeedsCustomersEdit(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        using var admin = Admin();
        var etag = await ETagOf(admin, id);
        using var client = _factory.CreateClientAs(caller);

        var response = await PutActive(client, id, etag, active: false);

        Assert.Equal(expected, response.StatusCode);
    }
}
