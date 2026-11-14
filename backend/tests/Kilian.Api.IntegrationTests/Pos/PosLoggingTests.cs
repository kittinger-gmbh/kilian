using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Principles III and IV for the point of sale (plan "Constitution check", <c>PosLog</c>): a sale logs one line with the register id, the
/// number, the kind and the line count, a refusal logs its code, and no line carries article names, EANs or amounts. Written before the
/// sale recorder logs anything (T064): the log lines do not exist yet, so the cases are red. The category is <c>Kilian.Api.Pos</c>.
/// </summary>
public sealed class PosLoggingTests : IClassFixture<KilianFactory>
{
    private const string LogCategory = "Kilian.Api.Pos";

    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public PosLoggingTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private sealed record LogEntry(string Category, LogLevel Level, string Text, Dictionary<string, string> Values);

    private sealed class CapturingProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = new Dictionary<string, string>();
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                    {
                        values[pair.Key] = pair.Value?.ToString() ?? "";
                    }
                }

                entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception) + exception, values));
            }
        }
    }

    private static string AllText(LogEntry entry) => entry.Text + " " + string.Join(' ', entry.Values.Select(v => v.Key + "=" + v.Value));

    private WebApplicationFactory<Program> CapturingHost(CapturingProvider provider) =>
        _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(provider).SetMinimumLevel(LogLevel.Trace))));

    private HttpClient UserClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.User)));
        return client;
    }

    [Fact]
    public async Task Sale_LogsOneLine_WithRegisterIdNumberKindAndLineCount()
    {
        var provider = new CapturingProvider();
        using var host = CapturingHost(provider);
        using var client = UserClient(host);
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var book = await SaleApi.SeedArticleAsync(_factory, 10m);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(
            Guid.CreateVersion7(),
            SaleApi.Line(candle, 2m, 4.50m),
            SaleApi.Line(book, 1m, 10.00m)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entries = provider.Entries.Where(e => e.Category == LogCategory).ToArray();
        var transaction = Assert.Single(entries, e =>
            e.Values.GetValueOrDefault("RegisterId") == setup.RegisterId.ToString() && e.Values.GetValueOrDefault("Number") == "1");
        Assert.Equal(LogLevel.Information, transaction.Level);
        Assert.Equal("Sale", transaction.Values.GetValueOrDefault("Kind"));
        Assert.Contains(entries, e => e.Values.GetValueOrDefault("LineCount") == "2");
    }

    [Fact]
    public async Task Refusal_LogsItsCode_AndTheRegister()
    {
        var provider = new CapturingProvider();
        using var host = CapturingHost(provider);
        using var client = UserClient(host);
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, false);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 4.50m)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var entries = provider.Entries.Where(e => e.Category == LogCategory).ToArray();
        var refused = Assert.Single(entries, e => e.Values.GetValueOrDefault("Code") == "registerInactive");
        Assert.Equal(setup.RegisterId.ToString(), refused.Values.GetValueOrDefault("RegisterId"));
    }

    [Fact]
    public async Task Sale_LogsNoArticleNamesEansOrAmounts()
    {
        var provider = new CapturingProvider();
        using var host = CapturingHost(provider);
        using var client = UserClient(host);
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m, "Geheimartikel Lakritz 77");

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(
            Guid.CreateVersion7(),
            SaleApi.Line(article, 2m, 7.77m, ean: "4006381333931")));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entries = provider.Entries.Where(e => e.Category == LogCategory).ToArray();
        Assert.NotEmpty(entries);
        Assert.All(entries, entry =>
        {
            var text = AllText(entry);
            Assert.DoesNotContain("Geheimartikel", text);
            Assert.DoesNotContain("4006381333931", text);
            Assert.DoesNotContain("7,77", text);
            Assert.DoesNotContain("7.77", text);
            Assert.DoesNotContain("15,54", text);
            Assert.DoesNotContain("15.54", text);
        });
    }
}
