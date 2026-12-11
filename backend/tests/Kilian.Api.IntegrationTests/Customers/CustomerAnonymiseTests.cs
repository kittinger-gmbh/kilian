using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Customers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// <c>POST /api/customers/{id}/anonymise</c> (FR-044, FR-045, SC-005, US5-2, US5-3): Admin only; refused without sales (<c>customerHasNoSales</c>)
/// and when already anonymised; wipes the personal columns, the card (row kept and blocked) and the personal changes of the history, adds one
/// <c>Anonymised</c> entry; sales, revenue and links stay; nothing of the former personal data remains in the database, the history or the
/// query, search, duplicates and details responses; no personal data in the logs. Written before the endpoint (T100): these tests fail until then.
/// </summary>
public sealed class CustomerAnonymiseTests : IClassFixture<KilianFactory>
{
    private const string AnonymisedEvent = "13";
    private static readonly string[] PersonalFields = ["firstName", "lastName", "street", "houseNumber", "plz", "place", "email", "phone", "cardNumber"];
    private static readonly string[] PersonalColumns =
        ["FirstName", "LastName", "Street", "HouseNumber", "Plz", "Place", "Email", "Phone", "CardEan", "DiscountLevelId"];

    private static int _name;

    private readonly KilianFactory _factory;

    // One provider for the class: the host is built once per class fixture, so a provider created per test would miss all but the first test.
    private static readonly CapturingLoggerProvider SharedLogs = new();

    private readonly CapturingLoggerProvider _logs = SharedLogs;

    public CustomerAnonymiseTests(KilianFactory factory)
    {
        _factory = factory;
        // The provider must be set before the host starts (the first request).
        factory.LogProvider = _logs;
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string Unique(string prefix) => $"{prefix}{Interlocked.Increment(ref _name)}x{Guid.NewGuid():N}";

    private static Task<HttpResponseMessage> Anonymise(HttpClient client, Guid id, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Post, $"{Url}/{id}/anonymise", ifMatch));

    private static async Task<JsonElement> Details(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    /// <summary>A change through the update endpoint: the history then holds personal changes to scrub.</summary>
    private static string PersonalBody(string firstName, string lastName, string street, string place, string email, string phone) =>
        JsonSerializer.Serialize(new { firstName, lastName, street, houseNumber = "3", plz = "1010", place, email, phone });

    private async Task<int> CountWhere(string sql, params (string Name, object Value)[] parameters) =>
        await Scalar<int>(_factory, sql, parameters);

    private async Task<List<(long Id, byte Event, DateTimeOffset OccurredAt, string ActorName, string Changes)>> HistoryOf(Guid id)
    {
        var rows = new List<(long, byte, DateTimeOffset, string, string)>();
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Event, OccurredAt, ActorName, Changes FROM HistoryEntries WHERE EntityType = 12 AND EntityId = @id ORDER BY Id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetInt64(0), reader.GetByte(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetString(3), reader.GetString(4)));
        }

        return rows;
    }

    /// <summary>Every text column of <c>Customers</c> and <c>HistoryEntries</c> that holds the needle (SC-005).</summary>
    private async Task<int> TextHits(string needle)
    {
        var columns = new List<(string Table, string Column)>();
        await using (var connection = new SqlConnection(_factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_NAME IN ('Customers', 'HistoryEntries') AND DATA_TYPE IN ('nvarchar', 'varchar', 'nchar', 'char', 'ntext', 'text')";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var hits = 0;
        foreach (var table in new[] { "Customers", "HistoryEntries" })
        {
            var predicate = string.Join(" OR ", columns.Where(c => c.Table == table).Select(c => $"[{c.Column}] LIKE '%' + @needle + '%'"));
            hits += await CountWhere($"SELECT COUNT(*) FROM [{table}] WHERE {predicate}", ("@needle", needle));
        }

        return hits;
    }

    [Fact]
    public async Task Anonymise_WithoutSales_IsRefused_WithCustomerHasNoSales()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");

        var response = await Anonymise(client, id, await ETagOf(client, id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerHasNoSales", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.Equal(1, await CountWhere("SELECT COUNT(*) FROM Customers WHERE Id = @id AND Status = 1", ("@id", id)));
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Anonymise_IsAdminOnly(Caller caller, HttpStatusCode expected)
    {
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);
        using var admin = Admin();
        var etag = await ETagOf(admin, id);
        using var client = _factory.CreateClientAs(caller);

        var response = await Anonymise(client, id, etag);

        Assert.Equal(expected, response.StatusCode);
        if (expected != HttpStatusCode.OK)
        {
            Assert.Equal(1, await CountWhere("SELECT COUNT(*) FROM Customers WHERE Id = @id AND Status = 1", ("@id", id)));
        }
    }

    [Fact]
    public async Task Anonymise_WipesThePersonalColumns_AndKeepsTheRecord()
    {
        using var client = Admin();
        var discountLevelId = await CustomerTestData.SeedDiscountLevelAsync(_factory);
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster", discountLevelId);
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);

        var response = await Anonymise(client, id, await ETagOf(client, id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal("anonymised", json.GetProperty("status").GetString());
        Assert.Equal($"Anonymisierter Kunde Nr. {json.GetProperty("number").GetInt32()}", json.GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("firstName").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("cardNumber").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("discountLevel").ValueKind);

        var columnsEmpty = string.Join(" AND ", PersonalColumns.Select(c => $"[{c}] IS NULL"));
        Assert.Equal(1, await CountWhere($"SELECT COUNT(*) FROM Customers WHERE Id = @id AND Status = 3 AND {columnsEmpty}", ("@id", id)));
    }

    [Fact]
    public async Task Anonymise_DetachesTheCard_AndTheNumberStaysBlocked()
    {
        using var client = Admin();
        var (id, card) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);

        Assert.Equal(HttpStatusCode.OK, (await Anonymise(client, id, await ETagOf(client, id))).StatusCode);

        var row = await CardRow(_factory, card);
        Assert.NotNull(row);
        Assert.Null(row!.CustomerId);
        var lookup = await client.PostAsJsonAsync($"{Url}/card-lookup", new { cardNumber = card });
        Assert.Equal("unknownCard", (await ReadJson(lookup)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Anonymise_KeepsSalesRevenueAndLinks()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id, total: 19.90m);
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id, total: 5.10m);
        var before = await Details(client, id);

        Assert.Equal(HttpStatusCode.OK, (await Anonymise(client, id, await ETagOf(client, id))).StatusCode);

        var after = await Details(client, id);
        Assert.Equal(before.GetProperty("revenue").GetDecimal(), after.GetProperty("revenue").GetDecimal());
        Assert.Equal(before.GetProperty("salesCount").GetInt32(), after.GetProperty("salesCount").GetInt32());
        Assert.Equal(2, await CountWhere("SELECT COUNT(*) FROM RegisterTransactions WHERE CustomerId = @id", ("@id", id)));
    }

    [Fact]
    public async Task Anonymise_RewritesTheHistory_AndAddsOneAnonymisedEntry()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);
        var changed = await client.SendAsync(Request(
            HttpMethod.Put,
            $"{Url}/{id}",
            await ETagOf(client, id),
            PersonalBody("Berta", "Neu", "Weg 2", "Wien", "berta@example.test", "+43 1 000")));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var before = await HistoryOf(id);
        Assert.Contains(before, row => row.Changes.Contains("\"firstName\"", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, (await Anonymise(client, id, changed.Headers.ETag!.Tag)).StatusCode);

        var after = await HistoryOf(id);
        Assert.Equal(before.Count + 1, after.Count);
        foreach (var row in before)
        {
            var kept = Assert.Single(after, r => r.Id == row.Id);
            Assert.Equal(row.Event, kept.Event);
            Assert.Equal(row.OccurredAt, kept.OccurredAt);
            Assert.Equal(row.ActorName, kept.ActorName);
        }

        foreach (var row in after)
        {
            using var changes = JsonDocument.Parse(row.Changes);
            foreach (var change in changes.RootElement.EnumerateArray())
            {
                Assert.DoesNotContain(change.GetProperty("field").GetString()!, PersonalFields);
            }
        }

        var anonymised = Assert.Single(after, r => r.Event == byte.Parse(AnonymisedEvent));
        Assert.Equal("[]", anonymised.Changes);
    }

    [Fact]
    public async Task Anonymise_LeavesNothingOfTheFormerPersonalData_InTheDatabaseOrTheResponses()
    {
        using var client = Admin();
        var tag = Unique("Scan");
        var digits = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString();
        var phone = "+43 1 " + digits;
        var (id, _) = await SeedWithCard(_factory, "Vorname" + tag, "Nachname" + tag);
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);
        var changed = await client.SendAsync(Request(
            HttpMethod.Put,
            $"{Url}/{id}",
            await ETagOf(client, id),
            PersonalBody("Vorname" + tag, "Nachname" + tag, "Gasse" + tag, "Ort" + tag, tag + "@example.test", phone)));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var needles = new[] { "Vorname" + tag, "Nachname" + tag, "Gasse" + tag, "Ort" + tag, tag + "@example.test", phone };
        Assert.Equal(HttpStatusCode.OK, (await Anonymise(client, id, changed.Headers.ETag!.Tag)).StatusCode);

        foreach (var needle in needles)
        {
            Assert.Equal(0, await TextHits(needle));
        }

        var query = await (await client.PostAsJsonAsync($"{Url}/query", new { name = tag, includeInactive = true })).Content.ReadAsStringAsync();
        var search = await (await client.PostAsJsonAsync($"{Url}/search", new { term = tag })).Content.ReadAsStringAsync();
        var duplicates = await (await client.PostAsJsonAsync($"{Url}/duplicates", new
        {
            firstName = "Vorname" + tag,
            lastName = "Nachname" + tag,
            street = "Gasse" + tag,
            houseNumber = "3",
            plz = "1010",
            place = "Ort" + tag,
        })).Content.ReadAsStringAsync();
        var details = await (await client.GetAsync($"{Url}/{id}")).Content.ReadAsStringAsync();
        foreach (var body in new[] { query, search, duplicates, details })
        {
            foreach (var needle in needles)
            {
                Assert.DoesNotContain(needle, body);
            }
        }
    }

    [Fact]
    public async Task Anonymise_TwiceIsRefused_WithCustomerAnonymised()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);
        Assert.Equal(HttpStatusCode.OK, (await Anonymise(client, id, await ETagOf(client, id))).StatusCode);

        var response = await Anonymise(client, id, await ETagOf(client, id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("customerAnonymised", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Anonymise_WithoutIfMatch_Is428_AndChangesNothing()
    {
        using var client = Admin();
        var (id, _) = await SeedWithCard(_factory, "Anna", "Muster");
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);

        var response = await Anonymise(client, id, null);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(1, await CountWhere("SELECT COUNT(*) FROM Customers WHERE Id = @id AND Status = 1", ("@id", id)));
    }

    [Fact]
    public async Task Anonymise_LogsTheIdOnly_NoPersonalData()
    {
        using var client = Admin();
        var tag = Unique("Log");
        var phone = "+43 " + Random.Shared.NextInt64(100_000_000, 999_999_999);
        var (id, _) = await SeedWithCard(_factory, "Vorname" + tag, "Nachname" + tag);
        await SetAddress(_factory, id, street: "Gasse" + tag, place: "Ort" + tag, email: tag + "@example.test", phone: phone);
        await CustomerTestData.SeedSaleForCustomerAsync(_factory, id);

        Assert.Equal(HttpStatusCode.OK, (await Anonymise(client, id, await ETagOf(client, id))).StatusCode);

        var lines = _logs.Entries.Where(line => line.Category.StartsWith("Kilian.Api.Customers", StringComparison.Ordinal)).ToList();
        Assert.Contains(lines, line => line.Values.TryGetValue("CustomerId", out var value) && value == id.ToString());
        var secrets = new[] { "Vorname" + tag, "Nachname" + tag, "Gasse" + tag, "Ort" + tag, tag + "@example.test", phone };
        foreach (var line in lines)
        {
            var text = line.Text + " " + string.Join(' ', line.Values.Select(v => v.Key + "=" + v.Value));
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, text);
            }
        }
    }
}
