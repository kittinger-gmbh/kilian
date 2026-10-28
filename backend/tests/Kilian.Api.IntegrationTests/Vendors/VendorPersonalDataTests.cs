using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Vendors;

/// <summary>Personal-data rules (data-model.md, research R7, constitution Principle IV) and the SC-005 list timing.</summary>
public sealed class VendorPersonalDataTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/vendors";
    private const string AdminName = "Test Person";
    private const string ActorOid = "11111111-1111-1111-1111-111111111111";

    private readonly KilianFactory _factory;

    public VendorPersonalDataTests(KilianFactory factory) => _factory = factory;

    private static HttpRequestMessage WithIfMatch(HttpMethod method, string url, string etag, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return request;
    }

    private sealed class CapturingProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(Messages);

        public void Dispose()
        {
        }

        private sealed class Capture(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = formatter(state, exception);
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    text += " " + string.Join(' ', pairs.Select(p => p.Value));
                }

                messages.Enqueue(text + exception);
            }
        }
    }

    [Fact]
    public async Task WriteResponsesAndList_NeverContainActorIdentity()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var name = $"Privacy {Guid.NewGuid():N}";
        var bodies = new List<string>();

        var created = await admin.PostAsJsonAsync(Url, new { name, calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        bodies.Add(await created.Content.ReadAsStringAsync());
        using var createdJson = JsonDocument.Parse(bodies[0]);
        var id = createdJson.RootElement.GetProperty("id").GetGuid();

        var put = await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"{Url}/{id}", created.Headers.ETag!.Tag, new { name, calculationFactor = 3 }));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        bodies.Add(await put.Content.ReadAsStringAsync());

        var active = await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"{Url}/{id}/active", put.Headers.ETag!.Tag, new { isActive = false }));
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        bodies.Add(await active.Content.ReadAsStringAsync());

        bodies.Add(await admin.GetStringAsync(Url));
        bodies.Add(await admin.GetStringAsync($"{Url}/{id}"));
        using var user = _factory.CreateClientAs(Caller.User);
        bodies.Add(await user.GetStringAsync(Url));

        Assert.All(bodies, body =>
        {
            Assert.DoesNotContain(ActorOid, body);
            Assert.DoesNotContain("actorId", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("actorName", body, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(bodies.Skip(3), body => Assert.Contains(name, body));
        // Users never see who acted, neither in the list nor in the details.
        Assert.DoesNotContain(AdminName, bodies[5]);
        Assert.DoesNotContain(AdminName, await user.GetStringAsync($"{Url}/{id}"));
    }

    [Fact]
    public async Task VendorEndpoints_DoNotLogVendorNamesOrActorIdentity()
    {
        var provider = new CapturingProvider();
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.Admin)));
        var name = $"Geheim {Guid.NewGuid():N}";
        var renamed = $"Umbenannt {Guid.NewGuid():N}";

        var created = await admin.PostAsJsonAsync(Url, new { name, calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = json.RootElement.GetProperty("id").GetGuid();
        var put = await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"{Url}/{id}", created.Headers.ETag!.Tag, new { name = renamed, calculationFactor = 3 }));
        var active = await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"{Url}/{id}/active", put.Headers.ETag!.Tag, new { isActive = false }));
        // A conflict and an invalid request go through the error paths.
        await admin.SendAsync(WithIfMatch(HttpMethod.Put, $"{Url}/{id}", created.Headers.ETag!.Tag, new { name = renamed, calculationFactor = 3 }));
        await admin.PostAsJsonAsync(Url, new { name = renamed, calculationFactor = 99 });
        await admin.GetAsync($"{Url}/{id}");
        await admin.GetAsync($"{Url}/{id}/history");
        var deleted = await admin.SendAsync(WithIfMatch(HttpMethod.Delete, $"{Url}/{id}", active.Headers.ETag!.Tag));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var logs = provider.Messages.ToArray();
        Assert.NotEmpty(logs);
        Assert.All(logs, message =>
        {
            Assert.DoesNotContain(name, message);
            Assert.DoesNotContain(renamed, message);
            Assert.DoesNotContain(ActorOid, message);
            Assert.DoesNotContain(AdminName, message);
        });
    }

    [Fact]
    public async Task List_With500Vendors_IsSortedAndFast()
    {
        // Own database, so the 500 seeded rows do not disturb the other tests of this class.
        using var factory = new KilianFactory();
        var prefix = "Perf";
        var names = Enumerable.Range(0, 500).Select(i => $"{prefix} {(i * 37 % 500):D3}").ToArray();
        await using (var connection = new SqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync();
            // Touch the schema through the app first so migrations have been applied.
            using (var warm = factory.CreateClientAs(Caller.Admin))
            {
                Assert.Equal(HttpStatusCode.OK, (await warm.GetAsync(Url)).StatusCode);
            }

            foreach (var chunk in names.Chunk(100))
            {
                var values = string.Join(',', chunk.Select((_, i) => $"(@id{i}, @n{i}, 2.50, @a{i})"));
                await using var command = connection.CreateCommand();
                command.CommandText = $"INSERT INTO Vendors (Id, Name, CalculationFactor, IsActive) VALUES {values}";
                for (var i = 0; i < chunk.Length; i++)
                {
                    command.Parameters.AddWithValue($"@id{i}", Guid.CreateVersion7());
                    command.Parameters.AddWithValue($"@n{i}", chunk[i]);
                    command.Parameters.AddWithValue($"@a{i}", i % 5 != 0);
                }

                await command.ExecuteNonQueryAsync();
            }
        }

        using var client = factory.CreateClientAs(Caller.Admin);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url)).StatusCode); // warm-up

        var stopwatch = Stopwatch.StartNew();
        var response = await client.GetAsync(Url);
        var body = await response.Content.ReadAsStringAsync();
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(body);
        var listed = json.RootElement.EnumerateArray().Select(v => v.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(500, listed.Length);
        Assert.Equal(listed.Order(StringComparer.Ordinal).ToArray(), listed);
        Console.WriteLine($"SC-005 backend: GET /api/vendors with 500 vendors took {stopwatch.ElapsedMilliseconds} ms");
        Assert.True(stopwatch.ElapsedMilliseconds < 1000, $"List took {stopwatch.ElapsedMilliseconds} ms");
    }
}
