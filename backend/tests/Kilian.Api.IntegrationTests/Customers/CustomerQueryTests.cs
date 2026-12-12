using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>POST /api/customers/query</c>: the Kunden list (FR-002–FR-004; SC-007). Filters and sort travel in the JSON body, never in the URL.
/// Each test uses its own tag in the names, so that its filters match only its own customers. Written before the endpoint (T046).
/// </summary>
public sealed class CustomerQueryTests : IClassFixture<KilianFactory>
{
    private const string QueryUrl = "/api/customers/query";

    private static int _sequence;

    private readonly KilianFactory _factory;

    public CustomerQueryTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient User() => _factory.CreateClientAs(Caller.User);

    /// <summary>A tag that is unique in the database and contains letters only, so that it can be a name.</summary>
    private static string Tag() => "Tag" + Interlocked.Increment(ref _sequence) + Guid.NewGuid().ToString("N")[..6];

    private static async Task<JsonElement> Query(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync(QueryUrl, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static List<Guid> Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToList();

    private static List<string> Names(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("displayName").GetString()!).ToList();

    private async Task<Guid> Seed(string firstName, string lastName, Guid? level = null, CustomerStatus status = CustomerStatus.Active) =>
        (await SeedWithCard(_factory, firstName, lastName, level, status)).Id;

    [Fact]
    public async Task Query_PagesOf50_WithTotals_SortedByLastThenFirstName()
    {
        using var client = User();
        var tag = Tag();
        for (var i = 0; i < 55; i++)
        {
            await Seed("Anna", $"{tag}{i:D2}");
        }

        var first = await Query(client, new { name = tag });
        var second = await Query(client, new { name = tag, page = 2 });

        Assert.Equal(1, first.GetProperty("page").GetInt32());
        Assert.Equal(50, first.GetProperty("pageSize").GetInt32());
        Assert.Equal(55, first.GetProperty("total").GetInt32());
        Assert.Equal(50, first.GetProperty("items").GetArrayLength());
        Assert.Equal(5, second.GetProperty("items").GetArrayLength());
        Assert.Equal(55, second.GetProperty("total").GetInt32());
        Assert.Equal(Enumerable.Range(0, 50).Select(i => $"{tag}{i:D2} Anna").ToList(), Names(first));
        Assert.Equal(Enumerable.Range(50, 5).Select(i => $"{tag}{i:D2} Anna").ToList(), Names(second));
        var activeInDatabase = await Scalar<int>(_factory, "SELECT COUNT(*) FROM Customers WHERE Status = 1");
        Assert.Equal(activeInDatabase, first.GetProperty("totalAll").GetInt32());
    }

    [Fact]
    public async Task Name_MatchesFirstOrLastName_CaseInsensitiveSubstring()
    {
        using var client = User();
        var tag = Tag();
        var byFirst = await Seed(tag + "Vorname", "Zeta");
        var byLast = await Seed("Eva", "Nachname" + tag);

        var upper = await Query(client, new { name = tag.ToUpperInvariant() });
        var middle = await Query(client, new { name = tag[2..6] });

        Assert.Contains(byFirst, Ids(upper));
        Assert.Contains(byLast, Ids(upper));
        Assert.Contains(byFirst, Ids(middle));
        Assert.Contains(byLast, Ids(middle));
    }

    [Fact]
    public async Task Address_MatchesStreetHouseNumberPlzOrt_Email_Phone_AndCardWithSpacesIgnored()
    {
        using var client = User();
        var tag = Tag();
        var digits = Interlocked.Increment(ref _sequence).ToString("D6");
        var id = await Seed("Anna", "Adressen" + tag);
        var card = await Scalar<string>(_factory, "SELECT CardEan FROM Customers WHERE Id = @id", ("@id", id));
        await SetAddress(
            _factory,
            id,
            street: "Str" + tag,
            houseNumber: "H" + tag,
            plz: "8" + digits[..3],
            place: "Ort" + tag,
            email: tag + "@mail.example.test",
            phone: "+43 699 " + digits);

        var cases = new (object Filter, string Field)[]
        {
            (new { address = "STR" + tag.ToUpperInvariant() }, "street"),
            (new { address = "h" + tag.ToLowerInvariant() }, "houseNumber"),
            (new { address = "8" + digits[..3] }, "plz"),
            (new { address = "ORT" + tag.ToUpperInvariant() }, "place"),
            (new { email = tag.ToLowerInvariant() }, "email"),
            (new { phone = digits }, "phone"),
            (new { cardNumber = card[..4] + " " + card[4..7] + "-" + card[7..] }, "cardNumber"),
        };

        foreach (var (filter, field) in cases)
        {
            var page = await Query(client, filter);
            Assert.True(Ids(page).Contains(id), $"The {field} filter does not find the customer.");
        }
    }

    [Fact]
    public async Task EveryFilterSet_MustMatch()
    {
        using var client = User();
        var tag = Tag();
        await Seed("Anna", "Konjunktion" + tag);

        var page = await Query(client, new { name = tag, address = "nomatch" + tag });

        Assert.Equal(0, page.GetProperty("total").GetInt32());
        Assert.Empty(Ids(page));
    }

    [Fact]
    public async Task DiscountLevel_ByIdAndNone()
    {
        using var client = User();
        var tag = Tag();
        var levelId = await CustomerTestData.SeedDiscountLevelAsync(_factory, 5m, "Stufe " + tag);
        var withLevel = await Seed("Anna", "Stufe" + tag, levelId);
        var without = await Seed("Berta", "Ohne" + tag);

        var byLevel = await Query(client, new { name = tag, discountLevel = levelId.ToString() });
        var none = await Query(client, new { name = tag, discountLevel = "none" });

        Assert.Equal([withLevel], Ids(byLevel));
        Assert.Equal([without], Ids(none));
    }

    [Fact]
    public async Task IncludeInactive_ShowsDeactivatedAndAnonymisedCustomers_OnlyWhenAsked()
    {
        using var client = User();
        var tag = Tag();
        var levelId = await CustomerTestData.SeedDiscountLevelAsync(_factory, 4m, "Inaktiv " + tag);
        var deactivated = await Seed("Anna", "Inaktiv" + tag, levelId, CustomerStatus.Deactivated);
        var anonymised = await CustomerTestData.SeedCustomerAsync(_factory, discountLevelId: levelId, status: CustomerStatus.Anonymised);

        var hidden = await Query(client, new { name = tag });
        var shown = await Query(client, new { name = tag, includeInactive = true });
        var anonymisedHidden = await Query(client, new { discountLevel = levelId.ToString() });
        var anonymisedShown = await Query(client, new { discountLevel = levelId.ToString(), includeInactive = true });

        Assert.Empty(Ids(hidden));
        Assert.Equal([deactivated], Ids(shown));
        Assert.DoesNotContain(anonymised, Ids(anonymisedHidden));
        Assert.Contains(anonymised, Ids(anonymisedShown));
        var anonymisedRow = anonymisedShown.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == anonymised);
        Assert.Equal("anonymised", anonymisedRow.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, anonymisedRow.GetProperty("firstName").ValueKind);
    }

    [Fact]
    public async Task Sort_ByNameBothDirections_BreaksTiesByFirstName()
    {
        using var client = User();
        var tag = Tag();
        await Seed("Berta", "Gleich" + tag);
        await Seed("Anna", "Gleich" + tag);
        await Seed("Clara", "Adam" + tag);

        var ascending = await Query(client, new { name = tag, sort = "name", direction = "asc" });
        var descending = await Query(client, new { name = tag, sort = "name", direction = "desc" });

        Assert.Equal(
            new[] { $"Adam{tag} Clara", $"Gleich{tag} Anna", $"Gleich{tag} Berta" },
            Names(ascending));
        Assert.Equal(
            new[] { $"Gleich{tag} Berta", $"Gleich{tag} Anna", $"Adam{tag} Clara" },
            Names(descending));
    }

    [Fact]
    public async Task Sort_ByCardNumber_BothDirections()
    {
        using var client = User();
        var tag = Tag();
        for (var i = 0; i < 4; i++)
        {
            await Seed("Anna", tag);
        }

        var ascending = await Query(client, new { name = tag, sort = "cardNumber", direction = "asc" });
        var descending = await Query(client, new { name = tag, sort = "cardNumber", direction = "desc" });

        var asc = ascending.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("cardNumber").GetString()!).ToList();
        var desc = descending.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("cardNumber").GetString()!).ToList();
        Assert.Equal(4, asc.Count);
        Assert.Equal(asc.OrderBy(c => c, StringComparer.Ordinal).ToList(), asc);
        Assert.Equal(asc.AsEnumerable().Reverse().ToList(), desc);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("address")]
    [InlineData("email")]
    [InlineData("phone")]
    [InlineData("discountLevel")]
    [InlineData("cardNumber")]
    public async Task Sort_AcceptsEveryColumn_InBothDirections(string sort)
    {
        using var client = User();
        var tag = Tag();
        await Seed("Anna", tag);

        foreach (var direction in new[] { "asc", "desc" })
        {
            var response = await client.PostAsJsonAsync(QueryUrl, new { name = tag, sort, direction });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("{\"sort\":\"bogus\"}")]
    [InlineData("{\"direction\":\"sideways\"}")]
    [InlineData("{\"page\":0}")]
    public async Task BadSortDirectionOrPage_Is400(string json)
    {
        using var client = User();

        var response = await client.PostAsync(QueryUrl, Json(json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
