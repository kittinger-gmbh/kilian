using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>POST /api/customers</c>: card numbers (FR-011–FR-014, research R4) and the field rules of data-model.md. Written before the endpoint
/// (T045): every test here fails with 404 until then.
/// </summary>
public sealed class CustomerCreateTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public CustomerCreateTests(KilianFactory factory)
    {
        _factory = factory;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    /// <summary>A valid create body; <paramref name="overrides"/> sets or, with <c>null</c>, sends a property as null.</summary>
    private static Dictionary<string, object?> Body(params (string Key, object? Value)[] overrides)
    {
        var body = new Dictionary<string, object?> { ["firstName"] = "Anna", ["lastName"] = "Muster" };
        foreach (var (key, value) in overrides)
        {
            body[key] = value;
        }

        return body;
    }

    private static string ReturnedCard(JsonElement json) => json.GetProperty("cardNumber").GetString()!;

    /// <summary>The body digits of a card number: the 5 digits after the prefix.</summary>
    private static int Body5(string card) => int.Parse(card.Substring(7, 5));

    /// <summary>The problem's field error codes; the body of a 400 is ValidationProblemDetails.</summary>
    private static async Task<JsonElement> Refused(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ReadJson(response);
    }

    [Fact]
    public async Task Create_WithoutCardNumber_GeneratesCardInTheRange_AndStoresAGeneratedRow()
    {
        using var client = Admin();

        var response = await client.PostAsJsonAsync(Url, Body());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        var id = json.GetProperty("id").GetGuid();
        var card = ReturnedCard(json);
        Assert.Matches("^2147391[0-9]{6}$", card);
        Assert.EndsWith($"/api/customers/{id}", response.Headers.Location!.ToString());
        Assert.Matches("^\"[0-9A-F]{16}\"$", response.Headers.ETag!.Tag);
        Assert.Equal("active", json.GetProperty("status").GetString());
        Assert.Equal("Muster Anna", json.GetProperty("displayName").GetString());
        Assert.Equal(WithCheckDigit(card[..12]), card);
        Assert.Equal(new CardRowInfo(id, 1), await CardRow(_factory, card));
    }

    [Fact]
    public async Task Create_TwoGeneratedCards_DifferAndAreNotConsecutive()
    {
        using var client = Admin();

        var firstResponse = await client.PostAsJsonAsync(Url, Body());
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var secondResponse = await client.PostAsJsonAsync(Url, Body());
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        var first = ReturnedCard(await ReadJson(firstResponse));
        var second = ReturnedCard(await ReadJson(secondResponse));

        Assert.NotEqual(first, second);
        Assert.NotEqual(1, Math.Abs(Body5(first) - Body5(second)));
    }

    [Fact]
    public async Task Create_WithSuppliedCard_IgnoresSpacesAndHyphens_AndStoresASuppliedRow()
    {
        using var client = Admin();
        // Not 02471: that is the body of the very first generated card (counter 0), which another test of this class may have issued.
        var card = Card("08642");
        var typed = $"{card[..4]}-{card[4..7]} {card[7..10]}-{card[10..]}";

        var response = await client.PostAsJsonAsync(Url, Body(("cardNumber", typed)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(card, ReturnedCard(json));
        Assert.Equal(new CardRowInfo(json.GetProperty("id").GetGuid(), 2), await CardRow(_factory, card));
    }

    [Fact]
    public async Task Create_CardNumberCodes_AreReturnedPerField()
    {
        using var client = Admin();
        var card = Card("02471");
        var wrongCheck = card[..12] + ((card[12] - '0' + 1) % 10);

        var cases = new (string Number, string Code)[]
        {
            ("21473910247", "invalidFormat"),
            ("2147391024A15", "invalidFormat"),
            (wrongCheck, "invalidCheckDigit"),
            (Card("00001", "2100000"), "outsideCustomerRange"),
        };

        foreach (var (number, code) in cases)
        {
            var problem = await Refused(await client.PostAsJsonAsync(Url, Body(("cardNumber", number))), HttpStatusCode.BadRequest);
            Assert.Equal([code], Errors(problem, "cardNumber"));
        }
    }

    [Fact]
    public async Task Create_CardNumberTaken_WhenAnActiveCustomerHoldsIt()
    {
        using var client = Admin();
        var (_, card) = await SeedWithCard(_factory, "Berta", "Taken");

        var problem = await Refused(await client.PostAsJsonAsync(Url, Body(("cardNumber", card))), HttpStatusCode.Conflict);

        Assert.Equal("cardNumberTaken", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_CardNumberTaken_ForTheNumberOfADeletedOrReplacedCustomer()
    {
        using var client = Admin();
        var card = Card("02472");
        // A deleted, anonymised or replaced holder leaves the row with CustomerId NULL: the number stays blocked.
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CustomerCardNumbers (Ean, CustomerId, Origin, IssuedAt) VALUES (@ean, NULL, 2, SYSDATETIMEOFFSET())",
            ("@ean", card));

        var problem = await Refused(await client.PostAsJsonAsync(Url, Body(("cardNumber", card))), HttpStatusCode.Conflict);

        Assert.Equal("cardNumberTaken", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_GeneratedNumber_SkipsTakenNumbers()
    {
        using var client = Admin();
        // The next counters of the sequence are taken by cards issued before (or entered by a user): the generated card must avoid them.
        var next = await Scalar<int>(_factory, "SELECT CAST(current_value AS int) FROM sys.sequences WHERE name = N'CustomerCardCounter'");
        var taken = Enumerable.Range(next, 4).Select(counter => CustomerCardsFormat(counter)).ToList();
        foreach (var blocked in taken)
        {
            await PosTestData.ExecuteAsync(
                _factory,
                "INSERT INTO CustomerCardNumbers (Ean, CustomerId, Origin, IssuedAt) VALUES (@ean, NULL, 2, SYSDATETIMEOFFSET())",
                ("@ean", blocked));
        }

        var response = await client.PostAsJsonAsync(Url, Body());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var card = ReturnedCard(await ReadJson(response));
        Assert.DoesNotContain(card, taken);
        Assert.Matches("^2147391[0-9]{6}$", card);
    }

    [Fact]
    public async Task Create_NameRules_RequiredAndTooLong()
    {
        using var client = Admin();

        var missing = await Refused(await client.PostAsJsonAsync(Url, Body(("firstName", null))), HttpStatusCode.BadRequest);
        Assert.Equal(["required"], Errors(missing, "firstName"));

        var blank = await Refused(await client.PostAsJsonAsync(Url, Body(("lastName", "   "))), HttpStatusCode.BadRequest);
        Assert.Equal(["required"], Errors(blank, "lastName"));

        var tooLong = await Refused(await client.PostAsJsonAsync(Url, Body(("firstName", new string('a', 101)))), HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(tooLong, "firstName"));

        var longLast = await Refused(await client.PostAsJsonAsync(Url, Body(("lastName", new string('b', 101)))), HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(longLast, "lastName"));

        var atLimit = await client.PostAsJsonAsync(Url, Body(("firstName", new string('a', 100))));
        Assert.Equal(HttpStatusCode.Created, atLimit.StatusCode);
    }

    [Fact]
    public async Task Create_AddressTextLengths_AreTooLongAboveTheLimit()
    {
        using var client = Admin();

        var street = await Refused(await client.PostAsJsonAsync(Url, Body(("street", new string('s', 151)))), HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(street, "street"));

        var house = await Refused(await client.PostAsJsonAsync(Url, Body(("houseNumber", new string('1', 31)))), HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(house, "houseNumber"));

        var place = await Refused(await client.PostAsJsonAsync(Url, Body(("place", new string('o', 101)))), HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(place, "place"));

        var atLimit = await client.PostAsJsonAsync(Url, Body(("street", new string('s', 150)), ("houseNumber", "12/3/5")));
        Assert.Equal(HttpStatusCode.Created, atLimit.StatusCode);
    }

    [Theory]
    [InlineData("602")]
    [InlineData("0123")]
    [InlineData("12345")]
    public async Task Create_Plz_MustBeFourDigitsNotStartingWithZero(string plz)
    {
        using var client = Admin();

        var problem = await Refused(await client.PostAsJsonAsync(Url, Body(("plz", plz))), HttpStatusCode.BadRequest);

        Assert.Equal(["invalidFormat"], Errors(problem, "plz"));
    }

    [Fact]
    public async Task Create_EmailAndPhone_FormatAndLength()
    {
        using var client = Admin();

        var email = await Refused(await client.PostAsJsonAsync(Url, Body(("email", "anna@"))), HttpStatusCode.BadRequest);
        Assert.Equal(["invalidFormat"], Errors(email, "email"));

        var longEmail = await Refused(
            await client.PostAsJsonAsync(Url, Body(("email", new string('a', 250) + "@x.at"))),
            HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(longEmail, "email"));

        var phone = await Refused(await client.PostAsJsonAsync(Url, Body(("phone", "abc"))), HttpStatusCode.BadRequest);
        Assert.Equal(["invalidCharacters"], Errors(phone, "phone"));

        var longPhone = await Refused(await client.PostAsJsonAsync(Url, Body(("phone", new string('1', 41)))), HttpStatusCode.BadRequest);
        Assert.Equal(["tooLong"], Errors(longPhone, "phone"));
    }

    [Fact]
    public async Task Create_DiscountLevelThatDoesNotExist_IsNotFound()
    {
        using var client = Admin();

        var problem = await Refused(
            await client.PostAsJsonAsync(Url, Body(("discountLevelId", Guid.NewGuid().ToString()))),
            HttpStatusCode.BadRequest);

        Assert.Equal(["notFound"], Errors(problem, "discountLevelId"));
    }

    [Fact]
    public async Task Create_TrimsTexts_AndWritesOneHistoryEntry()
    {
        using var client = Admin();

        var response = await client.PostAsJsonAsync(
            Url,
            Body(("firstName", "  Anna  "), ("lastName", " Muster "), ("street", "  Hauptstr. 5 ")));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal("Anna", json.GetProperty("firstName").GetString());
        Assert.Equal("Muster", json.GetProperty("lastName").GetString());
        Assert.Equal("Hauptstr. 5", json.GetProperty("street").GetString());
        Assert.Equal(1, await HistoryCount(_factory, json.GetProperty("id").GetGuid()));
    }

    /// <summary>A valid card with the given prefix and body; the check digit is computed by the test helper.</summary>
    private static string Card(string body5, string prefix = CustomerCards.Prefix) => CustomerApi.Card(body5, prefix);

    /// <summary>The card the production code issues for a counter (only used to pre-block numbers in the test).</summary>
    private static string CustomerCardsFormat(int counter) => CustomerCards.Format(counter);
}

/// <summary>
/// The card sequence runs out (FR-011, research R4): the endpoint answers 409 <c>customerRangeExhausted</c>. Its own database, because the
/// test moves the sequence to its last value.
/// </summary>
public sealed class CustomerCardExhaustionTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public CustomerCardExhaustionTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    [Fact]
    public async Task Create_WhenTheCardSequenceIsExhausted_Is409_CustomerRangeExhausted()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        // The last counter of the range: the first create takes it, the next finds the sequence exhausted (SQL error 11728).
        await PosTestData.ExecuteAsync(_factory, "ALTER SEQUENCE CustomerCardCounter RESTART WITH 99999");
        var body = new { firstName = "Anna", lastName = "Muster" };

        var last = await client.PostAsJsonAsync(Url, body);
        Assert.Equal(HttpStatusCode.Created, last.StatusCode);

        var exhausted = await client.PostAsJsonAsync(Url, body);
        Assert.Equal(HttpStatusCode.Conflict, exhausted.StatusCode);
        Assert.Equal("customerRangeExhausted", (await ReadJson(exhausted)).GetProperty("code").GetString());
    }
}
