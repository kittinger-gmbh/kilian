using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>The guard of <c>/api/printer-connector</c> (feature 011, T023): connector policy plus a valid printer assertion (research R2).</summary>
public sealed class PrinterConnectorAuthTests : IDisposable
{
    private const string PingUrl = "/api/printer-connector/ping";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterConnectorAuthTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private async Task<DateTimeOffset?> RefusedAt(Guid printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return (await db.PrinterStates.AsNoTracking().SingleAsync(s => s.PrinterId == printerId)).RefusedAttemptAt;
    }

    private static async Task AssertRefused(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("printerAssertionInvalid", json.RootElement.GetProperty("code").GetString());
    }

    private HttpClient ConnectorWithHeader(string? assertion, WebApplicationFactory<Program>? factory = null)
    {
        var client = (factory ?? _factory).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.LabelConnector)));
        if (assertion is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(PrinterApi.AssertionHeader, assertion);
        }

        return client;
    }

    [Fact]
    public async Task NoAssertion_Is403PrinterAssertionInvalid()
    {
        using var client = ConnectorWithHeader(null);
        using var response = await client.GetAsync(PingUrl);
        await AssertRefused(response);
    }

    [Fact]
    public async Task ValidAssertion_PassesAndTheHandlerSeesThePrinter()
    {
        var printer = await _api.SeedPrinter("Drucker 1");
        using var client = _api.ConnectorClient(printer);
        using var response = await client.GetAsync(PingUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(printer.Id, json.RootElement.GetProperty("printerId").GetGuid());
        Assert.Null(await RefusedAt(printer.Id));
    }

    [Fact]
    public async Task AssertionOfPrinterA_WithSubjectB_IsRefused_AndMarksB()
    {
        var a = await _api.SeedPrinter("A");
        var b = await _api.SeedPrinter("B");
        using var client = ConnectorWithHeader(PrinterApi.Assertion(b.Id, a.Certificate!, _factory.Time.GetUtcNow()));
        using var response = await client.GetAsync(PingUrl);
        await AssertRefused(response);
        Assert.NotNull(await RefusedAt(b.Id));
        Assert.Null(await RefusedAt(a.Id));
    }

    [Fact]
    public async Task UnknownPrinterId_IsRefused_AndNothingIsWritten()
    {
        var known = await _api.SeedPrinter("Known");
        var stranger = TestCertificates.Create(Guid.NewGuid(), now: _factory.Time.GetUtcNow());
        using var client = ConnectorWithHeader(PrinterApi.Assertion(Guid.NewGuid(), stranger, _factory.Time.GetUtcNow()));
        using var response = await client.GetAsync(PingUrl);
        await AssertRefused(response);
        Assert.Null(await RefusedAt(known.Id));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        Assert.Equal(1, await db.PrinterStates.CountAsync());
    }

    [Fact]
    public async Task UserToken_Is403()
    {
        var printer = await _api.SeedPrinter("Drucker 1");
        using var client = _factory.CreateClientAs(Caller.Admin);
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            PrinterApi.AssertionHeader, PrinterApi.Assertion(printer.Id, printer.Certificate!, _factory.Time.GetUtcNow()));
        using var response = await client.GetAsync(PingUrl);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredAssertion_IsRefused_AndMarksThePrinter()
    {
        var printer = await _api.SeedPrinter("Drucker 1");
        using var client = ConnectorWithHeader(PrinterApi.Assertion(printer.Id, printer.Certificate!, _factory.Time.GetUtcNow() - TimeSpan.FromMinutes(10)));
        using var response = await client.GetAsync(PingUrl);
        await AssertRefused(response);
        Assert.NotNull(await RefusedAt(printer.Id));
    }

    [Fact]
    public async Task Refusal_LogsPrinterAssertionRefused_WithIdAndReason()
    {
        var printer = await _api.SeedPrinter("Drucker 1");
        var logs = new CapturingProvider();
        using var capture = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = ConnectorWithHeader(
            PrinterApi.Assertion(printer.Id, printer.Certificate!, _factory.Time.GetUtcNow() - TimeSpan.FromMinutes(10)), capture);
        using var response = await client.GetAsync(PingUrl);
        await AssertRefused(response);
        Assert.Contains(logs.Messages, m => m.Contains("PrinterAssertionRefused") && m.Contains(printer.Id.ToString()) && m.Contains("expired"));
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

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception));
        }
    }
}
