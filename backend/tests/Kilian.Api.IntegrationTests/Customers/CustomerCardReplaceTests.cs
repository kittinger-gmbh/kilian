using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>PUT /api/customers/{id}/card</c> (FR-015, FR-042, US5-8): Admin only; a supplied or generated number replaces the lost one; the old
/// number is refused at the till (<c>unknownCard</c>) and never issued again (<c>cardNumberTaken</c>); the card codes as at create; the history
/// records <c>cardReplaced</c>; refused for deactivated (<c>customerInactive</c>) and anonymised (<c>customerAnonymised</c>) customers; <c>If-Match</c>
/// as elsewhere. Written before the endpoint (T100): these tests fail until then.
/// </summary>
public sealed class CustomerCardReplaceTests : IClassFixture<KilianFactory>
{
    private const string CardReplacedEvent = "14";

    private readonly KilianFactory _factory;

    public CustomerCardReplaceTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string Body(string? cardNumber) => JsonSerializer.Serialize(new { cardNumber });

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private static Task<HttpResponseMessage> Replace(HttpClient client, Guid id, string? ifMatch, string json) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/card", ifMatch, json));

    private static async Task<JsonElement> Refused(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await ReadJson(response);
    }

    private async Task<string?> CardOf(Guid id) =>
        await Scalar<string?>(_factory, "SELECT CardEan FROM Customers WHERE Id = @id", ("@id", id));

    private async Task<int> CardReplacedEntries(Guid id) =>
        await Scalar<int>(
            _factory,
            $"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {CustomerType} AND EntityId = @id AND Event = {CardReplacedEvent}",
            ("@id", id));

    [Fact]
    public async Task Replace_WithoutANumber_GeneratesANewOne_AndTheOldOneIsUnknownAtTheTill()
    {
        using var client = Admin();
        var (id, oldCard) = await SeedWithCard(_factory, "Anna", "Muster");

        var response = await Replace(client, id, await ETagOf(client, id), Body(null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var newCard = (await ReadJson(response)).GetProperty("cardNumber").GetString()!;
        Assert.NotEqual(oldCard, newCard);
        Assert.Matches("^2147391[0-9]{6}$", newCard);
        Assert.Equal(newCard, await CardOf(id));

        var old = await client.PostAsJsonAsync($"{Url}/card-lookup", new { cardNumber = oldCard });
        Assert.Equal("unknownCard", (await ReadJson(old)).GetProperty("code").GetString());
        var fresh = await client.PostAsJsonAsync($"{Url}/card-lookup", new { cardNumber = newCard });
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.Equal(id, (await ReadJson(fresh)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Replace_WithASuppliedNumber_UsesIt_AndRecordsItAsSupplied()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var supplied = Card("07531");

        var response = await Replace(client, id, await ETagOf(client, id), Body(supplied));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(supplied, (await ReadJson(response)).GetProperty("cardNumber").GetString());
        Assert.Equal(new CardRowInfo(id, 2), await CardRow(_factory, supplied));
    }

    [Fact]
    public async Task Replace_KeepsTheOldRow_DetachedAndBlocked_AndNeverIssuesTheOldNumberAgain()
    {
        using var client = Admin();
        var (id, oldCard) = await SeedWithCard(_factory, "Anna", "Muster");
        var replaced = await Replace(client, id, await ETagOf(client, id), Body(Card("07532")));
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);

        var row = await CardRow(_factory, oldCard);
        Assert.NotNull(row);
        Assert.Null(row!.CustomerId);

        var reuse = await Replace(client, id, replaced.Headers.ETag!.Tag, Body(oldCard));
        Assert.Equal(HttpStatusCode.Conflict, reuse.StatusCode);
        Assert.Equal("cardNumberTaken", (await ReadJson(reuse)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Replace_WithANumberOfAnotherActiveCustomer_IsRefused_WithCardNumberTaken()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var (_, otherCard) = await SeedWithCard(_factory, "Berta", "Anderer");

        var problem = await Refused(
            await Replace(client, id, await ETagOf(client, id), Body(otherCard)),
            HttpStatusCode.Conflict);

        Assert.Equal("cardNumberTaken", problem.GetProperty("code").GetString());
        Assert.Equal(card, await CardOf(id));
    }

    [Fact]
    public async Task Replace_CardNumberCodes_AreReturnedPerField()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var wrongCheck = Card("07533");
        wrongCheck = wrongCheck[..12] + ((wrongCheck[12] - '0' + 1) % 10);

        var cases = new (string Number, string Code)[]
        {
            ("21473910247", "invalidFormat"),
            ("2147391024A15", "invalidFormat"),
            (wrongCheck, "invalidCheckDigit"),
            (Card("00001", "2100000"), "outsideCustomerRange"),
        };

        foreach (var (number, code) in cases)
        {
            var problem = await Refused(
                await Replace(client, id, await ETagOf(client, id), Body(number)),
                HttpStatusCode.BadRequest);
            Assert.Equal([code], Errors(problem, "cardNumber"));
        }

        Assert.Equal(card, await CardOf(id));
    }

    [Fact]
    public async Task Replace_WritesACardReplacedHistoryEntry()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");

        Assert.Equal(HttpStatusCode.OK, (await Replace(client, id, await ETagOf(client, id), Body(null))).StatusCode);

        Assert.Equal(1, await CardReplacedEntries(id));
    }

    [Fact]
    public async Task Replace_OfADeactivatedCustomer_IsRefused_WithCustomerInactive()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster", status: CustomerStatus.Deactivated);

        var problem = await Refused(
            await Replace(client, id, await ETagOf(client, id), Body(null)),
            HttpStatusCode.Conflict);

        Assert.Equal("customerInactive", problem.GetProperty("code").GetString());
        Assert.Equal(card, await CardOf(id));
    }

    [Fact]
    public async Task Replace_OfAnAnonymisedCustomer_IsRefused_WithCustomerAnonymised()
    {
        using var client = Admin();
        var id = await CustomerTestData.SeedCustomerAsync(_factory, status: CustomerStatus.Anonymised);

        var problem = await Refused(
            await Replace(client, id, await ETagOf(client, id), Body(null)),
            HttpStatusCode.Conflict);

        Assert.Equal("customerAnonymised", problem.GetProperty("code").GetString());
        Assert.Null(await CardOf(id));
    }

    [Fact]
    public async Task Replace_WithoutIfMatch_Is428_AndChangesNothing()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");

        var response = await Replace(client, id, null, Body(null));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(card, await CardOf(id));
    }

    [Fact]
    public async Task Replace_StaleIfMatch_Is412_AndChangesNothing()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var stale = await ETagOf(client, id);
        Assert.Equal(HttpStatusCode.OK, (await Replace(client, id, stale, Body(null))).StatusCode);
        var afterFirst = await CardOf(id);

        var response = await Replace(client, id, stale, Body(Card("07534")));

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(afterFirst, await CardOf(id));
        Assert.NotEqual(card, afterFirst);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Replace_IsAdminOnly(Caller caller, HttpStatusCode expected)
    {
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        using var admin = Admin();
        var etag = await ETagOf(admin, id);
        using var client = _factory.CreateClientAs(caller);

        var response = await Replace(client, id, etag, Body(null));

        Assert.Equal(expected, response.StatusCode);
        if (expected != HttpStatusCode.OK)
        {
            Assert.Equal(card, await CardOf(id));
        }
    }
}
