using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Privacy and logging of the card payments (feature 013, T075; research R14): no line at Information or above carries the menu PIN, the
/// SumUp API key, the affiliate key or SumUp free text (<c>failure_reason</c>, <c>detail</c>, <c>message</c>); <c>CardPaymentStarted</c> and
/// <c>CardPaymentSettled</c> carry the documented properties, the payment id as the correlation id. The keys are fake values set through
/// configuration. <c>SumUpCall</c> is written by the real client only: its lines are checked in <c>SumUpClientTests</c>.
/// </summary>
public sealed class CardPaymentLoggingTests : IDisposable
{
    private const string ApiKey = "sk_test_KEY-FAKE-013-API";
    private const string AffiliateKey = "aff_test_KEY-FAKE-013-AFFILIATE";
    private const string FreeText = "card blocked SECRET-REASON";

    private readonly KilianFactory _factory = NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentLoggingTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static KilianFactory NewFactory()
    {
        var factory = new KilianFactory("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["Testing:FakeLabelConnector"] = "false",
            ["CardPayments:SweepIntervalSeconds"] = "0",
            ["SumUp:ApiKey"] = ApiKey,
            ["SumUp:AffiliateKey"] = AffiliateKey,
        });
        factory.LogProvider = new CapturingLoggerProvider();
        return factory;
    }

    private IEnumerable<CapturedLog> Logs => ((CapturingLoggerProvider)_factory.LogProvider!).Entries;

    private IEnumerable<CapturedLog> AtInformationOrAbove => Logs.Where(log => log.Level >= LogLevel.Information);

    private static string AllText(CapturedLog log) => log.Text + " " + string.Join(' ', log.Values.Select(v => v.Key + "=" + v.Value));

    private static void AssertDocumentedProperties(CapturedLog line, Guid paymentId, CardPaymentApi.Setup setup)
    {
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(paymentId.ToString(), line.Values.GetValueOrDefault("CardPaymentId"));
        Assert.Equal(setup.RegisterId.ToString(), line.Values.GetValueOrDefault("RegisterId"));
        Assert.Equal(setup.TerminalId.ToString(), line.Values.GetValueOrDefault("TerminalId"));
        Assert.Equal(47.00m, decimal.Parse(line.Values.GetValueOrDefault("Amount") ?? "", CultureInfo.CurrentCulture));
        Assert.False(string.IsNullOrEmpty(line.Values.GetValueOrDefault("Status")));
        Assert.True(long.TryParse(line.Values.GetValueOrDefault("DurationMs"), out var durationMs) && durationMs >= 0);
    }

    private async Task<string> RevealPinAsync(Guid terminalId)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"/api/card-terminals/{terminalId:D}/pin");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("pin").GetString()!;
    }

    [Fact]
    public async Task Payment_StartedAndSettled_CarryTheDocumentedProperties_AndThePaymentId()
    {
        var setup = await _api.SeedAsync();

        var started = await _api.StartOkAsync(setup, 47.00m);
        var paymentId = started.GetProperty("id").GetGuid();
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (settled, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", settled.GetProperty("status").GetString());

        var startLine = Assert.Single(Logs, l => l.Text.StartsWith("CardPaymentStarted ", StringComparison.Ordinal));
        AssertDocumentedProperties(startLine, paymentId, setup);
        var settledLine = Assert.Single(Logs, l => l.Text.StartsWith("CardPaymentSettled ", StringComparison.Ordinal));
        AssertDocumentedProperties(settledLine, paymentId, setup);
    }

    [Fact]
    public async Task DeclinedWithSumUpFreeText_TheTextAppearsNowhereAtInformationAndAbove()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Failed, FreeText));
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("failed", json.GetProperty("status").GetString());
        // The probe works: the reason reaches the Debug line only (R14), so the check below is not vacuous.
        Assert.Contains(Logs, l => l.Level == LogLevel.Debug && l.Text.Contains("SECRET-REASON", StringComparison.Ordinal));
        Assert.NotEmpty(AtInformationOrAbove);
        Assert.All(AtInformationOrAbove, log => Assert.DoesNotContain("SECRET-REASON", AllText(log), StringComparison.Ordinal));
        Assert.All(AtInformationOrAbove, log => Assert.DoesNotContain("card blocked", AllText(log), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApiKeys_NeverAppearAtInformationAndAbove()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        await _api.StartOkAsync(setup, 11.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);

        Assert.NotEmpty(AtInformationOrAbove);
        Assert.All(AtInformationOrAbove, log =>
        {
            Assert.DoesNotContain(ApiKey, AllText(log), StringComparison.Ordinal);
            Assert.DoesNotContain(AffiliateKey, AllText(log), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task CardBrandAndLastFourDigits_AreNeverLogged_AtAnyLevel()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (settled, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("4242", settled.GetProperty("sale").GetProperty("card").GetProperty("cardLast4").GetString());

        Assert.NotEmpty(Logs);
        // Standalone words, so that four digits inside a generated id (a GUID, a number) cannot match by accident.
        var cardWords = new Regex(@"(?<![\w-])(4242|VISA)(?![\w-])");
        Assert.All(Logs, log => Assert.False(cardWords.IsMatch(AllText(log)), $"The card data appears in: {log.Text}"));
    }

    [Fact]
    public async Task MenuPin_NeverAppearsAtInformationAndAbove_EvenDuringPayments()
    {
        var setup = await _api.SeedAsync();
        var pin = await RevealPinAsync(setup.TerminalId);
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);

        // A standalone four-digit word, so that a duration or a number inside an id cannot match by accident.
        var pinWord = new Regex($@"(?<![\w-]){Regex.Escape(pin)}(?![\w-])");
        Assert.NotEmpty(AtInformationOrAbove);
        Assert.All(AtInformationOrAbove, log => Assert.False(pinWord.IsMatch(AllText(log)), $"The PIN appears in: {log.Text}"));
    }
}
