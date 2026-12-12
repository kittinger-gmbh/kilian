using System.Data;
using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Performance budgets of the customers (feature 015, SC-001, SC-007, plan "Performance Goals"): customer list filters below 1 s
/// (SC-007), card lookup below 2 s end to end (SC-001), till search below 1 s, duplicate check below 300 ms, and the p95 of finalizing
/// a sale with a customer below 500 ms. The test applies the seed <c>backend/tests/Seed/customers-performance.sql</c> (10.000 customers)
/// to the factory database before the measurements; the seed refuses a database that already holds customers, so the factory database
/// must be fresh.
///
/// Excluded from the default run (category <c>Performance</c>). Run it on its own, with <c>KILIAN_TEST_SQL</c> set (CLAUDE.md, SQL Server
/// container):
/// <code>
/// dotnet test backend/tests/Kilian.Api.IntegrationTests --no-build -c Release --filter "Category=Performance" --logger "console;verbosity=normal"
/// </code>
/// The default run excludes it with <c>--filter "Category!=Performance"</c> (the CI filters of T123). The budgets are a release gate on
/// the machine that runs them, not a benchmark: a slower machine fails here before the users notice.
/// </summary>
[Trait("Category", "Performance")]
public sealed class CustomerPerformanceTests : IClassFixture<KilianFactory>, IAsyncLifetime
{
    private const int FinalizeSamples = 20;

    private static readonly SemaphoreSlim SeedLock = new(1, 1);
    private static bool _seeded;

    private readonly KilianFactory _factory;

    private Guid _sampleCustomerId;
    private string _sampleCard = "";
    private string _samplePlz = "";
    private string _sampleStreet = "";
    private string _sampleHouseNumber = "";
    private string _sampleLastName = "";
    private string _sampleFirstName = "";
    private string _sampleLevelName = "";
    private decimal _samplePercent;
    private Guid _sampleLevelId;

    public CustomerPerformanceTests(KilianFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        // The factory creates the database; starting the host applies the migrations.
        _ = _factory.CreateClient();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        // InitializeAsync runs for every test but the fixture (and its database) is shared: seed once, the seed refuses a second run.
        await SeedLock.WaitAsync();
        try
        {
            if (!_seeded)
            {
                var seed = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "backend", "tests", "Seed", "customers-performance.sql"));
                await using var seedCommand = connection.CreateCommand();
                seedCommand.CommandText = seed;
                seedCommand.CommandTimeout = 600;
                await seedCommand.ExecuteNonQueryAsync();
                _seeded = true;
            }
        }
        finally
        {
            SeedLock.Release();
        }

        // One active customer with a level, read back as the till and the list would see it.
        await using var sample = connection.CreateCommand();
        sample.CommandText = """
            SELECT TOP (1) c.Id, c.CardEan, c.Plz, c.Street, c.HouseNumber, c.FirstName, c.LastName, d.Id, d.Name, d.[Percent]
            FROM dbo.Customers AS c
            JOIN dbo.DiscountLevels AS d ON d.Id = c.DiscountLevelId
            WHERE c.Status = 1
            ORDER BY c.Number;
            """;
        await using var reader = await sample.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), "The seed holds no active customer with a discount level.");
        _sampleCustomerId = reader.GetGuid(0);
        _sampleCard = reader.GetString(1).Trim();
        _samplePlz = reader.GetString(2).Trim();
        _sampleStreet = reader.GetString(3);
        _sampleHouseNumber = reader.GetString(4);
        _sampleFirstName = reader.GetString(5);
        _sampleLastName = reader.GetString(6);
        _sampleLevelId = reader.GetGuid(7);
        _sampleLevelName = reader.GetString(8);
        _samplePercent = reader.GetDecimal(9);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ListFilters_TakeLessThanOneSecond_EachFilter()
    {
        using var client = _factory.CreateClientAs(Caller.User);
        var filters = new (string Filter, JsonObject Body)[]
        {
            ("Name", new JsonObject { ["name"] = _sampleLastName, ["sort"] = "name" }),
            ("Adresse", new JsonObject { ["address"] = _sampleStreet }),
            ("Kartennummer", new JsonObject { ["cardNumber"] = _sampleCard }),
            ("Rabattstufe", new JsonObject { ["discountLevel"] = _sampleLevelId.ToString() }),
        };

        foreach (var (filter, body) in filters)
        {
            // One warm-up request, then the measured one.
            await TimedPostAsync(client, "/api/customers/query", body);
            var (response, milliseconds) = await TimedPostAsync(client, "/api/customers/query", body);

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{filter}: {(int)response.StatusCode}");
            Assert.True(milliseconds < 1000, $"List filter {filter} took {milliseconds} ms (budget 1000 ms, SC-007).");
        }
    }

    [Fact]
    public async Task CardLookup_TakesLessThanTwoSeconds_EndToEnd()
    {
        using var client = _factory.CreateClientAs(Caller.User);
        var body = new JsonObject { ["cardNumber"] = _sampleCard };
        await TimedPostAsync(client, "/api/customers/card-lookup", body);

        var (response, milliseconds) = await TimedPostAsync(client, "/api/customers/card-lookup", body);

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"card-lookup: {(int)response.StatusCode}");
        Assert.True(milliseconds < 2000, $"Card lookup took {milliseconds} ms (budget 2000 ms, SC-001).");
    }

    [Fact]
    public async Task Search_TakesLessThanOneSecond()
    {
        using var client = _factory.CreateClientAs(Caller.User);
        var body = new JsonObject { ["term"] = _sampleLastName };
        await TimedPostAsync(client, "/api/customers/search", body);

        var (response, milliseconds) = await TimedPostAsync(client, "/api/customers/search", body);

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"search: {(int)response.StatusCode}");
        Assert.True(milliseconds < 1000, $"Till search took {milliseconds} ms (budget 1000 ms).");
    }

    [Fact]
    public async Task Duplicates_TakeLessThan300Milliseconds()
    {
        using var client = _factory.CreateClientAs(Caller.User);
        var body = new JsonObject
        {
            ["firstName"] = _sampleFirstName,
            ["lastName"] = _sampleLastName,
            ["street"] = _sampleStreet,
            ["houseNumber"] = _sampleHouseNumber,
            ["plz"] = _samplePlz,
            ["place"] = "Wien",
        };
        await TimedPostAsync(client, "/api/customers/duplicates", body);

        var (response, milliseconds) = await TimedPostAsync(client, "/api/customers/duplicates", body);

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"duplicates: {(int)response.StatusCode}");
        Assert.True(milliseconds < 300, $"Duplicate check took {milliseconds} ms (budget 300 ms).");
    }

    [Fact]
    public async Task FinalizeWithCustomer_P95StaysBelow500Milliseconds()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Kerze"));
        using var client = _factory.CreateClientAs(Caller.User);

        var samples = new List<long>(FinalizeSamples);
        for (var i = 0; i < FinalizeSamples; i++)
        {
            var line = SaleApi.Line(article, 1m, 10m);
            line["lineDiscountPercent"] = _samplePercent;
            line["lineDiscountSource"] = "customer";
            var sale = SaleApi.Sale(Guid.CreateVersion7(), line);
            sale["customer"] = new JsonObject
            {
                ["id"] = _sampleCustomerId.ToString(),
                ["discountPercent"] = _samplePercent,
                ["discountLevelName"] = _sampleLevelName,
            };

            var (response, milliseconds) = await TimedPostAsync(
                client, SaleApi.SalesUrl(setup.RegisterId), SaleApi.WithGiven(sale, 50m));

            Assert.True(response.StatusCode == HttpStatusCode.Created, $"finalize {i}: {(int)response.StatusCode}");
            samples.Add(milliseconds);
        }

        samples.Sort();
        var p95 = samples[(int)Math.Ceiling(0.95 * samples.Count) - 1];
        Assert.True(p95 < 500, $"Finalize with a customer: p95 {p95} ms over {FinalizeSamples} sales (budget 500 ms).");
    }

    private static async Task<(HttpResponseMessage Response, long Milliseconds)> TimedPostAsync(HttpClient client, string url, JsonNode body)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = await client.PostAsync(url, SaleApi.Content(body));
        stopwatch.Stop();
        return (response, stopwatch.ElapsedMilliseconds);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (global.json) was not found.");
    }
}
