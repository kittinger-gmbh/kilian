using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>DELETE /api/customers/{id}</c> (FR-043, US5-4): a customer without linked sales is deleted with its history, by any User or Admin; the
/// card number row stays blocked (<c>CustomerId</c> NULL) and is never issued again; a customer with a sale or cancellation is refused with
/// <c>customerHasSales</c>; <c>If-Match</c> as elsewhere. Written before the endpoint (T100): these tests fail until then.
/// </summary>
public sealed class CustomerDeleteTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public CustomerDeleteTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Delete, $"{Url}/{id}", ifMatch));

    private async Task<int> CustomerRows(Guid id) =>
        await Scalar<int>(_factory, "SELECT COUNT(*) FROM Customers WHERE Id = @id", ("@id", id));

    private async Task<int> HistoryRows(Guid id) =>
        await Scalar<int>(_factory, $"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {CustomerType} AND EntityId = @id", ("@id", id));

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.Admin)]
    public async Task Delete_WithoutSales_RemovesTheCustomerAndItsHistory(Caller caller)
    {
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        using var client = _factory.CreateClientAs(caller);
        // The seed writes no history; a change creates the first entries, so that the cascade has something to remove.
        var changed = await client.SendAsync(Request(
            HttpMethod.Put,
            $"{Url}/{id}",
            await ETagOf(client, id),
            JsonSerializer.Serialize(new { firstName = "Berta", lastName = "Muster", plz = "6020", place = "Innsbruck" })));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.True(await HistoryRows(id) > 0);

        var response = await Delete(client, id, changed.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await CustomerRows(id));
        Assert.Equal(0, await HistoryRows(id));
    }

    [Fact]
    public async Task Delete_KeepsTheCardRow_BlockedAndUnlinked()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var etag = await ETagOf(client, id);

        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, id, etag)).StatusCode);

        var row = await CardRow(_factory, card);
        Assert.NotNull(row);
        Assert.Null(row!.CustomerId);
    }

    [Fact]
    public async Task Delete_ThenTheSameCardCannotBeSupplied_Again()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var etag = await ETagOf(client, id);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, id, etag)).StatusCode);

        var response = await client.PostAsJsonAsync(Url, new
        {
            firstName = "Berta",
            lastName = "Neu",
            street = "Weg 2",
            houseNumber = "3",
            plz = "1010",
            place = "Wien",
            email = "berta@example.test",
            phone = "+43 1 000",
            cardNumber = card,
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("cardNumberTaken", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_TheCardOfADeletedCustomer_IsUnknownAtTheTill()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        var etag = await ETagOf(client, id);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, id, etag)).StatusCode);

        var response = await client.PostAsJsonAsync($"{Url}/card-lookup", new { cardNumber = card });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknownCard", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_WithASale_IsRefused_WithCustomerHasSales_AndKeepsTheCustomer()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);
        var etag = await ETagOf(client, id);

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerHasSales", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(1, await CustomerRows(id));
    }

    [Fact]
    public async Task Delete_WithOnlyACancelledSale_IsRefused_WithCustomerHasSales()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var saleId = await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);
        await CustomerTestData.SeedCancellationForCustomerAsync(_factory, saleId);
        var etag = await ETagOf(client, id);

        var response = await Delete(client, id, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerHasSales", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Delete_WithoutIfMatch_Is428_AndDeletesNothing()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");

        var response = await Delete(client, id, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(1, await CustomerRows(id));
    }

    [Fact]
    public async Task Delete_StaleIfMatch_Is412_AndDeletesNothing()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        var stale = await ETagOf(client, id);
        var changed = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", stale, JsonSerializer.Serialize(new { firstName = "Berta", lastName = "Muster", plz = "6020", place = "Innsbruck" })));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        var response = await Delete(client, id, stale);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(1, await CustomerRows(id));
    }

    [Fact]
    public async Task Delete_UnknownCustomer_Is404()
    {
        using var client = Admin();

        var response = await Delete(client, Guid.NewGuid(), "\"0000000000000000\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    public async Task Delete_NeedsCustomersEdit(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        using var admin = Admin();
        var etag = await ETagOf(admin, id);
        using var client = _factory.CreateClientAs(caller);

        var response = await Delete(client, id, etag);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(1, await CustomerRows(id));
    }
}
