using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// The till's customer lookup (feature 015, US2, FR-022 to FR-024, contract <c>lookupCustomerCard</c> and <c>searchCustomers</c>): a scanned
/// card returns the slim <c>TillCustomer</c> (no email, phone or street); an unissued, deleted, anonymised or replaced card is 404
/// <c>unknownCard</c>; a deactivated customer is 409 <c>customerInactive</c>; the search matches every word against one of nine attributes,
/// case-insensitively, over active customers only, at most 20 ordered by last name; both need <c>customers.view</c> and <c>pos.sell</c>;
/// personal data never travels in a URL and never reaches the logs. Written before the endpoints exist: red (404 routes) until T074.
/// </summary>
public sealed class CustomerTillLookupTests : IClassFixture<KilianFactory>
{
    private const string CardUrl = "/api/customers/card-lookup";
    private const string SearchUrl = "/api/customers/search";

    private readonly KilianFactory _factory;
    private readonly CapturingLoggerProvider _logs = new();

    public CustomerTillLookupTests(KilianFactory factory)
    {
        _factory = factory;
        // The provider must be set before the host starts (the first request).
        factory.LogProvider = _logs;
        _ = factory.CreateClient();
    }

    private static string Token() => Guid.NewGuid().ToString("N")[..12];

    private async Task<HttpResponseMessage> CardLookupAsync(string cardNumber, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync(CardUrl, CustomerApi.Json(JsonSerializer.Serialize(new { cardNumber })));
    }

    private async Task<HttpResponseMessage> SearchAsync(string term, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync(SearchUrl, CustomerApi.Json(JsonSerializer.Serialize(new { term })));
    }

    /// <summary>A card number of the range that no customer ever received (the seeded ones start at 50 000).</summary>
    private static string UnissuedCard() => CustomerApi.Card("0" + Random.Shared.Next(0, 10_000).ToString("D4"));

    /// <summary>Takes the card row away from its holder, as a replacement does (SQL): the number stays issued, without holder.</summary>
    private static Task ReleaseCardRowAsync(KilianFactory factory, string card) =>
        PosTestData.ExecuteAsync(factory, "UPDATE CustomerCardNumbers SET CustomerId = NULL WHERE Ean = @e", ("@e", card));

    // --- card lookup

    [Fact]
    public async Task CardLookup_ReturnsTheSlimTillCustomer_WithoutPersonalContactData()
    {
        var level = await CustomerTestData.SeedDiscountLevelAsync(_factory, 10m, $"Stamm {Token()}");
        var (id, card) = await CustomerApi.SeedWithCard(_factory, "Anna", $"Muster{Token()}", level);
        await CustomerApi.SetAddress(_factory, id, "Geheimgasse 7", "7", "6020", "Innsbruck", "anna.geheim@example.test", "+43 512 999999");

        var response = await CardLookupAsync(card);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await CustomerApi.ReadJson(response);
        Assert.Equal(id.ToString(), json.GetProperty("id").GetString());
        Assert.Equal(card, json.GetProperty("cardNumber").GetString());
        Assert.Equal("6020", json.GetProperty("plz").GetString());
        Assert.Equal("Innsbruck", json.GetProperty("place").GetString());
        Assert.Equal(10m, json.GetProperty("discountLevel").GetProperty("percent").GetDecimal());
        Assert.False(json.TryGetProperty("email", out _));
        Assert.False(json.TryGetProperty("phone", out _));
        Assert.False(json.TryGetProperty("street", out _));
        Assert.False(json.TryGetProperty("houseNumber", out _));
        Assert.DoesNotContain("Geheimgasse", json.ToString());
        Assert.DoesNotContain("example.test", json.ToString());
    }

    [Fact]
    public async Task CardLookup_UnissuedNumber_IsNotFoundWithUnknownCard()
    {
        var response = await CardLookupAsync(UnissuedCard());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknownCard", (await CustomerApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CardLookup_CardOfADeletedCustomer_IsNotFoundWithUnknownCard()
    {
        var (id, card) = await CustomerApi.SeedWithCard(_factory, "Berta", $"Gelöscht{Token()}");
        // Deletion: the card row loses its holder, then the customer row is gone.
        await ReleaseCardRowAsync(_factory, card);
        await PosTestData.ExecuteAsync(_factory, "DELETE FROM Customers WHERE Id = @c", ("@c", id));

        var response = await CardLookupAsync(card);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknownCard", (await CustomerApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CardLookup_CardOfAnAnonymisedCustomer_IsNotFoundWithUnknownCard()
    {
        var (id, card) = await CustomerApi.SeedWithCard(_factory, "Clara", $"Anonym{Token()}");
        await CustomerSaleApi.AnonymiseAsync(_factory, id);

        var response = await CardLookupAsync(card);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknownCard", (await CustomerApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CardLookup_ReplacedCard_IsNotFound_AndTheNewCardFindsTheCustomer()
    {
        var (id, oldCard) = await CustomerApi.SeedWithCard(_factory, "Dora", $"Ersatz{Token()}");
        var newCard = CustomerApi.NextSeededCard();
        await ReleaseCardRowAsync(_factory, oldCard);
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CustomerCardNumbers (Ean, CustomerId, Origin, IssuedAt) VALUES (@e, @c, 2, SYSDATETIMEOFFSET())",
            ("@e", newCard), ("@c", id));
        await PosTestData.ExecuteAsync(_factory, "UPDATE Customers SET CardEan = @e WHERE Id = @c", ("@e", newCard), ("@c", id));

        var old = await CardLookupAsync(oldCard);
        var current = await CardLookupAsync(newCard);

        Assert.Equal(HttpStatusCode.NotFound, old.StatusCode);
        Assert.Equal("unknownCard", (await CustomerApi.ReadJson(old)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(id.ToString(), (await CustomerApi.ReadJson(current)).GetProperty("id").GetString());
    }

    [Fact]
    public async Task CardLookup_DeactivatedCustomer_IsConflictWithCustomerInactive()
    {
        var (_, card) = await CustomerApi.SeedWithCard(_factory, "Emil", $"Pause{Token()}", status: Kilian.Api.Customers.CustomerStatus.Deactivated);

        var response = await CardLookupAsync(card);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerInactive", (await CustomerApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CardLookup_MalformedNumber_IsAValidationProblem()
    {
        var response = await CardLookupAsync("12345");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    public async Task CardLookup_NeedsTheTillPermissions(Caller caller, HttpStatusCode expected)
    {
        var (_, card) = await CustomerApi.SeedWithCard(_factory, "Fritz", $"Recht{Token()}");

        var response = await CardLookupAsync(card, caller);

        Assert.Equal(expected, response.StatusCode);
    }

    // --- search

    [Fact]
    public async Task Search_EveryWordMatchesOneAttribute_AndTheSearchIsCaseInsensitive()
    {
        var token = Token();
        var (id, _) = await CustomerApi.SeedWithCard(_factory, "Lena", $"Schmid{token}");
        await CustomerApi.SetAddress(_factory, id, $"Zirkusweg{token}", "3", "6900", "Bregenz", $"lena.{token}@example.test", "+43 5574 000111");

        var response = await SearchAsync($"LENA SCHMID{token} bregenz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await CustomerApi.ReadJson(response)).EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Contains(id.ToString(), items);
    }

    [Fact]
    public async Task Search_MatchesEveryAttribute_StreetEmailPhoneAndCardNumber()
    {
        var token = Token();
        var (id, card) = await CustomerApi.SeedWithCard(_factory, "Otto", $"Vielfalt{token}");
        await CustomerApi.SetAddress(_factory, id, $"Zirkusweg{token}", "3", "6900", "Bregenz", $"otto.{token}@example.test", $"+43 {token}");

        foreach (var term in new[] { $"zirkusweg{token}", $"OTTO.{token.ToUpperInvariant()}@EXAMPLE.TEST", $"+43 {token}", card })
        {
            var response = await SearchAsync(term);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var ids = (await CustomerApi.ReadJson(response)).EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
            Assert.Contains(id.ToString(), ids);
        }
    }

    [Fact]
    public async Task Search_ReturnsTheSlimShape_WithoutEmailPhoneOrStreet()
    {
        var token = Token();
        var (id, _) = await CustomerApi.SeedWithCard(_factory, "Pia", $"Schlank{token}");
        await CustomerApi.SetAddress(_factory, id, $"Hintergasse{token}", "9", "6020", "Innsbruck", $"pia.{token}@example.test", "+43 512 222333");

        var response = await SearchAsync(token);

        var item = (await CustomerApi.ReadJson(response)).EnumerateArray().Single();
        Assert.Equal(id.ToString(), item.GetProperty("id").GetString());
        Assert.False(item.TryGetProperty("email", out _));
        Assert.False(item.TryGetProperty("phone", out _));
        Assert.False(item.TryGetProperty("street", out _));
        Assert.False(item.TryGetProperty("houseNumber", out _));
        Assert.Equal("6020", item.GetProperty("plz").GetString());
        Assert.Equal("Innsbruck", item.GetProperty("place").GetString());
        Assert.Equal(JsonValueKind.String, item.GetProperty("cardNumber").ValueKind);
    }

    [Fact]
    public async Task Search_ReturnsActiveCustomersOnly()
    {
        var token = Token();
        await CustomerApi.SeedWithCard(_factory, "Ruth", $"Aktiv{token}");
        var (inactive, _) = await CustomerApi.SeedWithCard(_factory, "Ruth", $"Passiv{token}", status: Kilian.Api.Customers.CustomerStatus.Deactivated);

        var response = await SearchAsync($"Ruth {token}");

        var ids = (await CustomerApi.ReadJson(response)).EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.DoesNotContain(inactive.ToString(), ids);
        Assert.Single(ids);
    }

    [Fact]
    public async Task Search_ReturnsAtMostTwentyCustomers_OrderedByLastName()
    {
        var token = Token();
        for (var i = 0; i < 21; i++)
        {
            await CustomerApi.SeedWithCard(_factory, "Massen", $"Ordnung{token}-{i:D2}");
        }

        var response = await SearchAsync(token);

        var lastNames = (await CustomerApi.ReadJson(response)).EnumerateArray().Select(e => e.GetProperty("displayName").GetString()!).ToList();
        Assert.Equal(20, lastNames.Count);
        Assert.Equal(lastNames.OrderBy(n => n, StringComparer.Ordinal).ToList(), lastNames);
        Assert.Contains(lastNames, name => name.StartsWith($"Ordnung{token}-00 ", StringComparison.Ordinal));
        Assert.DoesNotContain(lastNames, name => name.EndsWith("-20", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_TreatsWildcardCharactersAsText()
    {
        var response = await SearchAsync("%");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await CustomerApi.ReadJson(response)).EnumerateArray());
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    public async Task Search_NeedsTheTillPermissions(Caller caller, HttpStatusCode expected)
    {
        var response = await SearchAsync(Token(), caller);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task LookupAndSearch_LogNoPersonalData()
    {
        var token = Token();
        var (id, card) = await CustomerApi.SeedWithCard(_factory, "Quirin", $"Geheim{token}");
        await CustomerApi.SetAddress(_factory, id, $"Logweg{token}", "1", "6020", "Innsbruck", $"quirin.{token}@example.test", "+43 512 555666");
        _logs.Entries.Clear();

        var found = await SearchAsync(token);
        var scanned = await CardLookupAsync(card);

        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal(HttpStatusCode.OK, scanned.StatusCode);
        var text = string.Join('\n', _logs.Entries.Select(line => line.Text + " " + string.Join(' ', line.Values.Select(v => v.Key + "=" + v.Value))));
        Assert.DoesNotContain(token, text);
        Assert.DoesNotContain(card, text);
        Assert.DoesNotContain("Quirin", text);
    }
}
