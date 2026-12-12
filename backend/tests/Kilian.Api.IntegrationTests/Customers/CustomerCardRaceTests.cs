using System.Net;
using System.Net.Http.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Parallel creates (feature 015, US1 edge, SC-004; research R4): generated card numbers and customer numbers never collide, and of two
/// creates with the same pre-printed number exactly one wins. Written before the endpoint (T045).
/// </summary>
public sealed class CustomerCardRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public CustomerCardRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    [Fact]
    public async Task TwentyParallelCreates_AllSucceed_WithDifferentCardNumbersAndNumbers()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            Task.Run(() => client.PostAsJsonAsync(Url, new { firstName = "Anna" + i, lastName = "Race" }))));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var created = new List<(Guid Id, string Card)>();
        foreach (var response in responses)
        {
            var json = await ReadJson(response);
            created.Add((json.GetProperty("id").GetGuid(), json.GetProperty("cardNumber").GetString()!));
        }

        Assert.Equal(20, created.Select(c => c.Card).Distinct().Count());
        var numbers = new List<int>();
        foreach (var (id, card) in created)
        {
            Assert.Equal(new CardRowInfo(id, 1), await CardRow(_factory, card));
            numbers.Add(await Scalar<int>(_factory, "SELECT [Number] FROM Customers WHERE Id = @id", ("@id", id)));
        }

        Assert.Equal(20, numbers.Distinct().Count());
    }

    [Fact]
    public async Task ParallelCreates_WithTheSameSuppliedNumber_ExactlyOneWins()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var card = Card("04711");

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(i =>
            Task.Run(() => client.PostAsJsonAsync(Url, new { firstName = "Anna" + i, lastName = "Same", cardNumber = card }))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        var loser = responses.Single(r => r.StatusCode != HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
        Assert.Equal("cardNumberTaken", (await ReadJson(loser)).GetProperty("code").GetString());
        Assert.Equal(1, await Scalar<int>(_factory, "SELECT COUNT(*) FROM Customers WHERE CardEan = @card", ("@card", card)));
        Assert.Equal(1, await Scalar<int>(_factory, "SELECT COUNT(*) FROM CustomerCardNumbers WHERE Ean = @card", ("@card", card)));
    }
}
