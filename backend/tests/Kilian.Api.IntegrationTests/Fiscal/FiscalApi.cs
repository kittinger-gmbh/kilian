using Kilian.Api.Fiscal;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Shared helpers of the fiscal tests (feature 012): the factory of the printer tests (test relay, test credential store, public base URL), the E2E
/// host with the fake fiskaltrust cloud cashbox and the signing worker.
/// </summary>
internal sealed class FiscalApi(KilianFactory factory)
{
    public static KilianFactory NewFactory() => PrinterApi.NewFactory();

    /// <summary>
    /// An E2E host with every fake on (feature 012, T019, T057): the test relay, the in-process fake label connector (receipt printers print into it), the fake fiskaltrust cloud cashbox and, unless <paramref name="autoPrint"/> is off, the automatic receipt
    /// printer with a 200 ms poll. The clock starts at the real time and stands still, like the other E2E hosts of the suites.
    /// </summary>
    public static KilianFactory NewE2EFactory(bool autoPrint = true, IReadOnlyDictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "Test",
            ["Printers:CredentialStore"] = "Test",
            ["Printers:PublicBaseUrl"] = PrinterApi.PublicBaseUrl,
            ["Printers:TenantId"] = KilianFactory.TenantId,
            ["Printers:KilianClientId"] = KilianFactory.ClientId,
            ["Printers:ConnectorClientId"] = PrinterApi.ConnectorClientId,
            ["Receipts:AutoPrint:Enabled"] = autoPrint ? "true" : "false",
            ["Receipts:AutoPrint:PollInterval"] = "00:00:00.200",
        };
        foreach (var (key, value) in extra ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        var created = new KilianFactory("E2E", settings);
        created.Time.SetUtcNow(DateTimeOffset.UtcNow);
        return created;
    }

    /// <summary>The fake fiskaltrust cloud cashbox of an E2E host (T121): switch its mode, read its calls.</summary>
    public FakeFiscalCloud Cloud => factory.Services.GetRequiredService<FakeFiscalCloud>();

    /// <summary>The signing worker of the host. A test that steps it by hand switches the background loop off with <see cref="ManualWorker"/>.</summary>
    public FiscalSigningWorker Worker => factory.Services.GetRequiredService<FiscalSigningWorker>();

    /// <summary>The setting that switches the background loop of the worker off (<c>Fiscal:Worker:Enabled</c>): the test steps it with <see cref="FiscalSigningWorker.RunPassAsync"/>.</summary>
    public static IReadOnlyDictionary<string, string?> ManualWorker { get; } = new Dictionary<string, string?> { ["Fiscal:Worker:Enabled"] = "false" };

    /// <summary><c>PUT /api/test/fiscal-cloud</c> on an E2E host (T137): how the fake cloud answers (<c>ok</c> | <c>deviceFailed</c> | <c>unreachable</c> | <c>credentialsRejected</c>); the worker's back-off is dropped.</summary>
    public async Task SetFakeFiscalCloudAsync(string mode)
    {
        using var client = factory.CreateClient();
        using var content = new StringContent(
            System.Text.Json.JsonSerializer.Serialize(new { mode }),
            System.Text.Encoding.UTF8,
            "application/json");
        using var response = await client.PutAsync("/api/test/fiscal-cloud", content);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    public KilianFactory Factory => factory;

    public TestLabelRelay Relay => factory.Services.GetRequiredService<ILabelRelay>() as TestLabelRelay
        ?? throw new InvalidOperationException("The fiscal tests need the test label relay.");

    public TestPrinterCredentials Store => factory.Services.GetRequiredService<TestPrinterCredentials>();
}
