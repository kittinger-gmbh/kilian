using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Principle IV for customers (FR-046): the structured logs of create, update, query and duplicates carry the customer id and counts, never
/// a name, address, email, phone or card number. Written before the endpoints (T045, T046).
/// </summary>
public sealed class CustomerLoggingTests : IClassFixture<KilianFactory>
{
    private const string LogCategory = "Kilian.Api.Customers";

    private readonly KilianFactory _factory;
    private readonly CapturingLoggerProvider _logs = new();

    public CustomerLoggingTests(KilianFactory factory)
    {
        _factory = factory;
        // The provider must be set before the host starts (the first request).
        factory.LogProvider = _logs;
        _ = factory.CreateClient();
    }

    private static string AllText(CapturedLog line) =>
        line.Text + " " + string.Join(' ', line.Values.Select(v => v.Key + "=" + v.Value));

    [Fact]
    public async Task Actions_LogIdsAndCounts_ButNoPersonalData()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var secret = Guid.NewGuid().ToString("N");
        var digits = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString();
        var secrets = new List<string> { "Geheim" + secret, "Geheimgasse" + secret, "anna" + secret + "@example.test", digits };

        var created = await client.PostAsJsonAsync(Url, new
        {
            firstName = "Anna" + secret,
            lastName = "Geheim" + secret,
            street = "Geheimgasse" + secret,
            houseNumber = "7",
            plz = "6020",
            place = "Innsbruck" + secret,
            email = "anna" + secret + "@example.test",
            phone = "+43 " + digits,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var json = await ReadJson(created);
        var id = json.GetProperty("id").GetGuid();
        var card = json.GetProperty("cardNumber").GetString()!;
        secrets.Add(card);

        var updated = await client.SendAsync(Request(
            HttpMethod.Put,
            $"{Url}/{id}",
            created.Headers.ETag!.Tag,
            JsonSerializer.Serialize(new { firstName = "Berta" + secret, lastName = "Geheim" + secret, plz = "6020", place = "Innsbruck" + secret })));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var query = await client.PostAsJsonAsync("/api/customers/query", new { name = "Geheim" + secret });
        Assert.Equal(HttpStatusCode.OK, query.StatusCode);

        var duplicates = await client.PostAsJsonAsync($"{Url}/duplicates", new
        {
            firstName = "Berta" + secret,
            lastName = "Geheim" + secret,
            street = "Geheimgasse" + secret,
            houseNumber = "7",
            plz = "6020",
            place = "Innsbruck" + secret,
        });
        Assert.Equal(HttpStatusCode.OK, duplicates.StatusCode);

        var lines = _logs.Entries.Where(line => line.Category.StartsWith(LogCategory, StringComparison.Ordinal)).ToList();
        Assert.True(lines.Count(line => line.Values.ContainsKey("CustomerId")) >= 2, "Create and update log the customer id.");
        Assert.Contains(lines, line => line.Values.Keys.Any(key => key.EndsWith("Count", StringComparison.Ordinal)));
        Assert.Contains(lines, line => line.Values.TryGetValue("CustomerId", out var value) && value == id.ToString());
        foreach (var line in lines)
        {
            foreach (var value in secrets)
            {
                Assert.DoesNotContain(value, AllText(line));
            }
        }
    }
}
