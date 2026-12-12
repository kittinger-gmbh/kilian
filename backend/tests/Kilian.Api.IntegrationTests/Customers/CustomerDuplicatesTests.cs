using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>POST /api/customers/duplicates</c> (FR-008; research R10; US1-7, US1-8): the warning by name and place and by address, folded as
/// <c>DuplicateKeys</c> defines it. The warning never blocks a save. Each test uses its own PLZ and Ort, because every seeded customer
/// otherwise shares the address the seed fixes. Written before the endpoint (T046).
/// </summary>
public sealed class CustomerDuplicatesTests : IClassFixture<KilianFactory>
{
    private const string DuplicatesUrl = "/api/customers/duplicates";

    private static int _sequence;

    private readonly KilianFactory _factory;

    public CustomerDuplicatesTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient User() => _factory.CreateClientAs(Caller.User);

    /// <summary>A PLZ and a town no other test of this class uses: 7 followed by three digits, and a unique Ort.</summary>
    private static (string Plz, string Place, string Tag) Area()
    {
        var number = Interlocked.Increment(ref _sequence);
        return ("7" + (number % 1000).ToString("D3"), "Ort" + number + "x" + Guid.NewGuid().ToString("N")[..6], "Dup" + number + "x" + Guid.NewGuid().ToString("N")[..6]);
    }

    private static async Task<JsonElement> Duplicates(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync(DuplicatesUrl, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static List<Guid> Ids(JsonElement list) =>
        list.EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToList();

    [Fact]
    public async Task SameNameAndPlaceIgnoringCaseAndSpaces_IsAByNameMatch()
    {
        using var client = User();
        var (plz, place, tag) = Area();
        var (id, _) = await SeedWithCard(_factory, "Anna", tag);
        await SetAddress(_factory, id, street: "Lindenweg " + tag, houseNumber: "1", plz: plz, place: place);

        var json = await Duplicates(client, new
        {
            firstName = " ANNA ",
            lastName = tag.ToUpperInvariant(),
            street = "Andere Gasse",
            houseNumber = "99",
            plz,
            place = place.ToUpperInvariant(),
        });

        Assert.Contains(id, Ids(json.GetProperty("byName")));
        Assert.DoesNotContain(id, Ids(json.GetProperty("byAddress")));
    }

    [Fact]
    public async Task SameStreetHouseNumberPlzAndPlace_FoldedStrasseAndCase_IsAnAddressMatch()
    {
        using var client = User();
        var (plz, place, tag) = Area();
        var (id, _) = await SeedWithCard(_factory, "Otto" + tag, "Meier" + tag);
        // "Hauptstr." and "HAUPTSTRASSE" fold to the same street key (DuplicateKeys, R10).
        await SetAddress(_factory, id, street: "Hauptstr.", houseNumber: "5", plz: plz, place: place);

        var json = await Duplicates(client, new
        {
            firstName = "Else" + tag,
            lastName = "Huber" + tag,
            street = "HAUPTSTRASSE",
            houseNumber = "5",
            plz,
            place = place.ToUpperInvariant(),
        });

        Assert.Contains(id, Ids(json.GetProperty("byAddress")));
        Assert.DoesNotContain(id, Ids(json.GetProperty("byName")));
    }

    [Fact]
    public async Task TheEditedCustomer_IsExcludedFromBothLists()
    {
        using var client = User();
        var (plz, place, tag) = Area();
        var (id, _) = await SeedWithCard(_factory, "Anna", tag);
        await SetAddress(_factory, id, street: "Feldweg " + tag, houseNumber: "2", plz: plz, place: place);

        var json = await Duplicates(client, new
        {
            id,
            firstName = "Anna",
            lastName = tag,
            street = "Feldweg " + tag,
            houseNumber = "2",
            plz,
            place,
        });

        Assert.Empty(Ids(json.GetProperty("byName")));
        Assert.Empty(Ids(json.GetProperty("byAddress")));
    }

    [Fact]
    public async Task WithoutPlz_BothListsAreEmpty()
    {
        using var client = User();
        var (plz, place, tag) = Area();
        var (id, _) = await SeedWithCard(_factory, "Anna", tag);
        await SetAddress(_factory, id, street: "Bergweg " + tag, houseNumber: "4", plz: plz, place: place);

        var json = await Duplicates(client, new
        {
            firstName = "Anna",
            lastName = tag,
            street = "Bergweg " + tag,
            houseNumber = "4",
            place,
        });

        Assert.Empty(Ids(json.GetProperty("byName")));
        Assert.Empty(Ids(json.GetProperty("byAddress")));
    }

    [Fact]
    public async Task AtMostFivePerKind()
    {
        using var client = User();
        var (plz, place, tag) = Area();
        for (var i = 0; i < 7; i++)
        {
            var (id, _) = await SeedWithCard(_factory, "Anna", tag);
            await SetAddress(_factory, id, street: "Ringstrasse " + tag, houseNumber: "8", plz: plz, place: place);
        }

        var json = await Duplicates(client, new
        {
            firstName = "Anna",
            lastName = tag,
            street = "Ringstrasse " + tag,
            houseNumber = "8",
            plz,
            place,
        });

        Assert.Equal(5, json.GetProperty("byName").GetArrayLength());
        Assert.Equal(5, json.GetProperty("byAddress").GetArrayLength());
    }

    [Fact]
    public async Task TheResponse_HoldsNoEmailOrPhone()
    {
        using var client = User();
        var (plz, place, tag) = Area();
        var (id, _) = await SeedWithCard(_factory, "Anna", tag);
        await SetAddress(_factory, id, street: "Talweg " + tag, houseNumber: "6", plz: plz, place: place, email: "mail" + tag + "@example.test", phone: "+43 512 555111");

        var response = await client.PostAsJsonAsync(DuplicatesUrl, new { firstName = "Anna", lastName = tag, street = "Talweg " + tag, houseNumber = "6", plz, place });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("example.test", raw);
        Assert.DoesNotContain("555111", raw);
        var match = (await ReadJson(response)).GetProperty("byName").EnumerateArray().Single();
        Assert.False(match.TryGetProperty("email", out _));
        Assert.False(match.TryGetProperty("phone", out _));
    }

    [Fact]
    public async Task Saving_IsNeverRefusedForADuplicate()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var (plz, place, tag) = Area();
        var (id, _) = await SeedWithCard(_factory, "Anna", tag);
        await SetAddress(_factory, id, street: "Wiesenweg " + tag, houseNumber: "3", plz: plz, place: place);

        var response = await admin.PostAsJsonAsync(Url, new
        {
            firstName = "Anna",
            lastName = tag,
            street = "Wiesenweg " + tag,
            houseNumber = "3",
            plz,
            place,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
