using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Telemetry;

public sealed class ClientErrorEndpointTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/client-errors";
    private const string UserOid = "11111111-1111-1111-1111-111111111111";

    private readonly KilianFactory _factory;

    public ClientErrorEndpointTests(KilianFactory factory) => _factory = factory;

    [Fact]
    public async Task ValidReport_Returns202AndLogsUserIdWithoutTokens()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.User)));

        var response = await client.PostAsync(Url, Json(ValidReport()));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var entry = Assert.Single(logs.Entries, e => e.State.Any(s => s.Value?.ToString() == "/start"));
        Assert.Contains(entry.State, s => s.Value?.ToString() == UserOid);
        Assert.Contains(entry.State, s => s.Value?.ToString() == "/start");
        Assert.Contains(entry.State, s => s.Value?.ToString() == "abc1234");
        Assert.Contains(entry.State, s => s.Value?.ToString() == new string('a', 32));
        Assert.DoesNotContain("Bearer", entry.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OptionalFieldsMayBeOmitted()
    {
        using var client = CreateClient(_factory, Caller.User);
        var report = ValidReport();
        report.Remove("stack");
        report.Remove("traceId");

        var response = await client.PostAsync(Url, Json(report));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_Returns401()
    {
        using var client = CreateClient(_factory, Caller.Anonymous);

        var response = await client.PostAsync(Url, Json(ValidReport()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UserWithoutRole_Returns403()
    {
        using var client = CreateClient(_factory, Caller.NoRole);

        var response = await client.PostAsync(Url, Json(ValidReport()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task NonJsonContentType_Returns415()
    {
        using var client = CreateClient(_factory, Caller.User);
        using var content = new StringContent(ValidReport().ToJsonString(), Encoding.UTF8, "text/plain");

        var response = await client.PostAsync(Url, content);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task BodyOver16KB_IsRejected()
    {
        using var client = CreateClient(_factory, Caller.User);
        var report = ValidReport();
        report["stack"] = new string('x', 17 * 1024);

        var response = await client.PostAsync(Url, Json(report));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task TwentyFirstReportWithinAMinute_Returns429()
    {
        using var factory = new KilianFactory();
        using var client = CreateClient(factory, Caller.User);

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(Url, Json(ValidReport()))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync(Url, Json(ValidReport()))).StatusCode);

        // The limit is per user: another user is unaffected.
        using var other = factory.CreateClient();
        var token = factory.Jwt.Mint(TestJwt.For(Caller.User) with { Oid = "99999999-9999-9999-9999-999999999999" });
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Accepted, (await other.PostAsync(Url, Json(ValidReport()))).StatusCode);
    }

    public static TheoryData<string, object?> InvalidFields => new()
    {
        { "message", null },
        { "message", "" },
        { "message", new string('m', 1001) },
        { "stack", new string('s', 8001) },
        { "route", null },
        { "route", "" },
        { "route", "start" },
        { "route", "//evil.example/start" },
        { "route", "https://evil.example/start" },
        { "route", "/" + new string('r', 300) },
        { "releaseVersion", null },
        { "releaseVersion", new string('v', 65) },
        { "traceId", "ABC" },
        { "traceId", new string('A', 32) },
        { "traceId", new string('a', 31) },
        { "traceId", new string('a', 33) },
        { "traceId", new string('g', 32) },
        { "occurredAt", null },
        { "occurredAt", "yesterday" },
        { "occurredAt", "2026-13-45T00:00:00Z" },
    };

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task InvalidField_Returns400ProblemDetails(string field, object? value)
    {
        using var client = CreateClient(_factory, Caller.User);
        var report = ValidReport();
        report[field] = value is null ? null : JsonValue.Create(value);

        var response = await client.PostAsync(Url, Json(report));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData("message", 1000)]
    [InlineData("stack", 8000)]
    [InlineData("releaseVersion", 64)]
    public async Task FieldAtMaximumLength_IsAccepted(string field, int length)
    {
        using var client = CreateClient(_factory, Caller.User);
        var report = ValidReport();
        report[field] = new string('x', length);

        var response = await client.PostAsync(Url, Json(report));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task RouteAtMaximumLength_IsAccepted()
    {
        using var client = CreateClient(_factory, Caller.User);
        var report = ValidReport();
        report["route"] = "/" + new string('r', 299);

        var response = await client.PostAsync(Url, Json(report));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task MissingRequiredFields_Return400()
    {
        using var client = CreateClient(_factory, Caller.User);

        var response = await client.PostAsync(Url, Json(new JsonObject()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Each client is a distinct user, so the per-user rate limit never leaks between tests.
    private static HttpClient CreateClient(KilianFactory factory, Caller caller)
    {
        var client = factory.CreateClient();
        if (caller != Caller.Anonymous)
        {
            var token = factory.Jwt.Mint(TestJwt.For(caller) with { Oid = Guid.NewGuid().ToString() });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }


    private static StringContent Json(JsonObject body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static JsonObject ValidReport() => new()
    {
        ["message"] = "boom",
        ["stack"] = "Error: boom\n    at x (app.js:1:1)",
        ["route"] = "/start",
        ["releaseVersion"] = "abc1234",
        ["traceId"] = new string('a', 32),
        ["occurredAt"] = "2026-05-01T10:00:00Z",
    };

    private sealed record LogEntry(string Text, IReadOnlyList<KeyValuePair<string, object?>> State);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<LogEntry> _entries = [];

        // Snapshot under the same lock the writers use: background threads may still be logging while the test asserts.
        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        private void Add(LogEntry entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var pairs = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
                owner.Add(new LogEntry(formatter(state, exception), [.. pairs]));
            }
        }
    }
}
