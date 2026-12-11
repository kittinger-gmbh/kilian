using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Shared helpers of the customer tests (feature 015, US1): the request shapes, valid card numbers computed independently of the
/// production code, and seeding customers with addresses directly in the database (<see cref="CustomerTestData"/>).
/// </summary>
internal static class CustomerApi
{
    public const string Url = "/api/customers";
    public const byte CustomerType = 12; // HistoryEntityType.Customer

    /// <summary>Counters of seeded card numbers start here, far from the small counters the sequence hands out in one test class.</summary>
    private static int _seedCounter = 50_000;

    public static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    public static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>The field's error codes of a validation problem (<c>errors</c> of ProblemDetails).</summary>
    public static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    public static HttpRequestMessage Request(HttpMethod method, string url, string? ifMatch = null, string? json = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = json is null ? null : Json(json) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    /// <summary>
    /// A valid card number of the customer range for a 5-digit body: prefix <c>2147391</c>, the body and the GS1 check digit computed here
    /// (independently of <see cref="CustomerCards"/>). Pass the prefix to build a card outside the range.
    /// </summary>
    public static string Card(string body5, string prefix = CustomerCards.Prefix) => WithCheckDigit(prefix + body5);

    /// <summary>The 13-digit EAN for twelve digits: appends the GS1 check digit.</summary>
    public static string WithCheckDigit(string twelveDigits)
    {
        var sum = 0;
        for (var i = 0; i < twelveDigits.Length; i++)
        {
            sum += (twelveDigits[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        }

        return twelveDigits + ((10 - sum % 10) % 10);
    }

    /// <summary>A card number the production code would issue for a fresh counter (seeded customers take counters from 50 000 on).</summary>
    public static string NextSeededCard() => CustomerCards.Format(Interlocked.Increment(ref _seedCounter));

    /// <summary>Seeds an active customer with a card and the given name, through the database, and returns its id and card.</summary>
    public static async Task<(Guid Id, string Card)> SeedWithCard(
        KilianFactory factory,
        string firstName,
        string lastName,
        Guid? discountLevelId = null,
        CustomerStatus status = CustomerStatus.Active)
    {
        var card = NextSeededCard();
        var id = await CustomerTestData.SeedCustomerAsync(factory, firstName, lastName, card, discountLevelId, status);
        return (id, card);
    }

    /// <summary>Overwrites the address and contact fields of a seeded customer (the seed fixes them to one value).</summary>
    public static Task SetAddress(
        KilianFactory factory,
        Guid id,
        string? street = null,
        string? houseNumber = null,
        string? plz = null,
        string? place = null,
        string? email = null,
        string? phone = null) =>
        PosTestData.ExecuteAsync(
            factory,
            "UPDATE Customers SET Street = @street, HouseNumber = @house, Plz = @plz, Place = @place, Email = @email, Phone = @phone WHERE Id = @id",
            ("@id", id),
            ("@street", (object?)street ?? DBNull.Value),
            ("@house", (object?)houseNumber ?? DBNull.Value),
            ("@plz", (object?)plz ?? DBNull.Value),
            ("@place", (object?)place ?? DBNull.Value),
            ("@email", (object?)email ?? DBNull.Value),
            ("@phone", (object?)phone ?? DBNull.Value));

    /// <summary>A single value of a SQL query against the factory's database.</summary>
    public static async Task<T> Scalar<T>(KilianFactory factory, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? default! : (T)result;
    }

    /// <summary>The number of history entries of one customer.</summary>
    public static Task<int> HistoryCount(KilianFactory factory, Guid id) =>
        Scalar<int>(factory, $"SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = {CustomerType} AND EntityId = @id", ("@id", id));

    /// <summary>A row of <c>CustomerCardNumbers</c>: the holder (<c>null</c> after deletion, anonymisation or replacement) and the origin (1 generated, 2 supplied).</summary>
    public sealed record CardRowInfo(Guid? CustomerId, byte Origin);

    /// <summary>The row of a card number ever issued, or <c>null</c> when the number was never issued.</summary>
    public static async Task<CardRowInfo?> CardRow(KilianFactory factory, string card)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CustomerId, Origin FROM CustomerCardNumbers WHERE Ean = @ean";
        command.Parameters.AddWithValue("@ean", card);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        Guid? holder = reader.IsDBNull(0) ? null : reader.GetGuid(0);
        return new CardRowInfo(holder, reader.GetByte(1));
    }
}
