using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;

namespace Kilian.Api.IntegrationTests.Registers;

/// <summary>
/// The register's "Bondrucker" (feature 012, T033; spec FR-043, FR-044; data-model <c>Registers.ReceiptPrinterId</c>; research R12):
/// <c>receiptPrinterId</c> on <c>/api/registers</c> accepts a receipt printer in any status, refuses a label printer (400
/// <c>notReceiptPrinter</c>) and an unknown printer (404 <c>printerNotFound</c>), clears with <c>null</c>, may be shared, needs
/// <c>If-Match</c>, is recorded in the history as <c>receiptPrinter</c>, and is read back as <c>receiptPrinter { id, name, status }</c>.
/// The printers are created through <see cref="PrinterApi"/> with the test relay, so their effective status can be set.
/// </summary>
public sealed class RegisterReceiptPrinterTests : IDisposable
{
    private const string Url = "/api/registers";

    private static int _nextAssetNumber = 2600;

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _printers;

    public RegisterReceiptPrinterTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    /// <summary>A register with its location and account, and the ETag of its last write.</summary>
    private sealed record Kasse(Guid Id, string Name, Guid LocationId, Guid AccountId, string ETag);

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string Code(JsonElement problem) => problem.GetProperty("code").GetString()!;

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private async Task<Kasse> CreateKasse(HttpClient client)
    {
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager"));
        var account = await PosTestData.SeedAssetAccountAsync(_factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var name = Unique("Kasse");
        using var response = await client.PostAsync(Url, Json(new { name, locationId = location, accountId = account }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJson(response);
        return new Kasse(body.GetProperty("id").GetGuid(), name, location, account, response.Headers.ETag!.Tag);
    }

    /// <summary>PUT the register with the given printer (<c>null</c> clears it) and the given If-Match value (<c>null</c> omits it).</summary>
    private static Task<HttpResponseMessage> SetPrinter(HttpClient client, Kasse kasse, string? eTag, Guid? printerId) =>
        Send(
            client,
            HttpMethod.Put,
            $"{Url}/{kasse.Id}",
            eTag,
            Json(new { name = kasse.Name, locationId = kasse.LocationId, accountId = kasse.AccountId, receiptPrinterId = printerId }));

    private static async Task<JsonElement> Get(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"{Url}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    /// <summary>A receipt printer (TSP143) with a certificate; not connected unless the test connects it.</summary>
    private Task<SeededPrinter> ReceiptPrinter(string name) => _printers.SeedPrinter(name, model: PrinterModel.TSP143);

    // ------------------------------------------------------------------ accepted in any status

    [Theory]
    [InlineData("notSetUp")]
    [InlineData("notConnected")]
    [InlineData("switchedOff")]
    [InlineData("ready")]
    public async Task ReceiptPrinter_IsAcceptedInAnyStatus_AndReadBackWithIt(string status)
    {
        var printer = status == "notSetUp"
            ? await _printers.SeedPrinter(Unique("Bondrucker"), withCertificate: false, model: PrinterModel.TSP143)
            : await ReceiptPrinter(Unique("Bondrucker"));
        if (status is "switchedOff" or "ready")
        {
            _printers.SetConnected(printer.Id, true);
            await _printers.ReportState(printer, status == "ready" ? PrinterReportedStatus.Ready : PrinterReportedStatus.SwitchedOff);
        }

        using var client = Admin();
        var kasse = await CreateKasse(client);

        using var response = await SetPrinter(client, kasse, kasse.ETag, printer.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await ReadJson(response);
        Assert.Equal(printer.Id, details.GetProperty("receiptPrinter").GetProperty("id").GetGuid());

        var receiptPrinter = (await Get(client, kasse.Id)).GetProperty("receiptPrinter");
        Assert.Equal(printer.Id, receiptPrinter.GetProperty("id").GetGuid());
        Assert.Equal(printer.Name, receiptPrinter.GetProperty("name").GetString());
        Assert.Equal(status, receiptPrinter.GetProperty("status").GetString());
    }

    [Fact]
    public async Task NewRegister_HasNoReceiptPrinter()
    {
        using var client = Admin();

        var kasse = await CreateKasse(client);

        Assert.Equal(JsonValueKind.Null, (await Get(client, kasse.Id)).GetProperty("receiptPrinter").ValueKind);
    }

    [Fact]
    public async Task ReceiptPrinterStatus_IsTheEffectiveStatusOfFeature011_AndChangesWithTheConnection()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var printer = await ReceiptPrinter(Unique("Bondrucker"));
        using var chosen = await SetPrinter(client, kasse, kasse.ETag, printer.Id);
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        Assert.Equal("notConnected", (await ReadJson(chosen)).GetProperty("receiptPrinter").GetProperty("status").GetString());

        _printers.SetConnected(printer.Id, true);
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);

        Assert.Equal("ready", (await Get(client, kasse.Id)).GetProperty("receiptPrinter").GetProperty("status").GetString());
    }

    // ------------------------------------------------------------------ refusals

    [Fact]
    public async Task LabelPrinter_Returns400NotReceiptPrinter_AndTheRegisterKeepsItsValue()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var label = await _printers.SeedPrinter(Unique("Etiketten"), model: PrinterModel.LW450);

        using var response = await SetPrinter(client, kasse, kasse.ETag, label.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notReceiptPrinter"], Errors(await ReadJson(response), "receiptPrinterId"));
        Assert.Equal(JsonValueKind.Null, (await Get(client, kasse.Id)).GetProperty("receiptPrinter").ValueKind);
    }

    [Fact]
    public async Task UnknownPrinter_Returns404PrinterNotFound_AndTheRegisterKeepsItsValue()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);

        using var response = await SetPrinter(client, kasse, kasse.ETag, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("printerNotFound", Code(await ReadJson(response)));
        Assert.Equal(JsonValueKind.Null, (await Get(client, kasse.Id)).GetProperty("receiptPrinter").ValueKind);
    }

    [Fact]
    public async Task Create_ValidatesReceiptPrinterLikeUpdate()
    {
        using var client = Admin();
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager"));
        var account = await PosTestData.SeedAssetAccountAsync(_factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var label = await _printers.SeedPrinter(Unique("Etiketten"), model: PrinterModel.LW450);

        using var response = await client.PostAsync(
            Url,
            Json(new { name = Unique("Kasse"), locationId = location, accountId = account, receiptPrinterId = label.Id }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notReceiptPrinter"], Errors(await ReadJson(response), "receiptPrinterId"));
    }

    [Fact]
    public async Task Update_WithoutIfMatch_Returns428_AndNothingChanges()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var printer = await ReceiptPrinter(Unique("Bondrucker"));

        using var response = await SetPrinter(client, kasse, null, printer.Id);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Get(client, kasse.Id)).GetProperty("receiptPrinter").ValueKind);
    }

    [Fact]
    public async Task Update_WithStaleIfMatch_Returns412_AndKeepsTheCurrentPrinter()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var first = await ReceiptPrinter(Unique("Bondrucker 1"));
        var second = await ReceiptPrinter(Unique("Bondrucker 2"));
        using var changed = await SetPrinter(client, kasse, kasse.ETag, first.Id);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        using var stale = await SetPrinter(client, kasse, kasse.ETag, second.Id);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(first.Id, (await Get(client, kasse.Id)).GetProperty("receiptPrinter").GetProperty("id").GetGuid());
    }

    // ------------------------------------------------------------------ clearing and sharing

    [Fact]
    public async Task Null_ClearsTheReceiptPrinter()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var printer = await ReceiptPrinter(Unique("Bondrucker"));
        using var chosen = await SetPrinter(client, kasse, kasse.ETag, printer.Id);
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);

        using var cleared = await SetPrinter(client, kasse, chosen.Headers.ETag!.Tag, null);

        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadJson(cleared)).GetProperty("receiptPrinter").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await Get(client, kasse.Id)).GetProperty("receiptPrinter").ValueKind);
    }

    [Fact]
    public async Task SeveralRegisters_MayChooseTheSamePrinter()
    {
        using var client = Admin();
        var printer = await ReceiptPrinter(Unique("Bondrucker"));
        var first = await CreateKasse(client);
        var second = await CreateKasse(client);

        using var firstChosen = await SetPrinter(client, first, first.ETag, printer.Id);
        using var secondChosen = await SetPrinter(client, second, second.ETag, printer.Id);

        Assert.Equal(HttpStatusCode.OK, firstChosen.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondChosen.StatusCode);
        Assert.Equal(printer.Id, (await Get(client, first.Id)).GetProperty("receiptPrinter").GetProperty("id").GetGuid());
        Assert.Equal(printer.Id, (await Get(client, second.Id)).GetProperty("receiptPrinter").GetProperty("id").GetGuid());
    }

    // ------------------------------------------------------------------ history

    [Fact]
    public async Task ChangingTheReceiptPrinter_IsRecordedAsReceiptPrinterWithOldAndNewName()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var first = await ReceiptPrinter(Unique("Bondrucker Theke"));
        var second = await ReceiptPrinter(Unique("Bondrucker Lager"));
        using var chosen = await SetPrinter(client, kasse, kasse.ETag, first.Id);
        using var changed = await SetPrinter(client, kasse, chosen.Headers.ETag!.Tag, second.Id);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        using var historyResponse = await client.GetAsync($"{Url}/{kasse.Id}/history");
        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);

        // Newest first: the printer change is the latest entry.
        var latest = (await ReadJson(historyResponse)).EnumerateArray().First();
        Assert.Equal("Changed", latest.GetProperty("event").GetString());
        var change = latest.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "receiptPrinter");
        Assert.Equal(first.Name, change.GetProperty("old").GetString());
        Assert.Equal(second.Name, change.GetProperty("new").GetString());
    }

    [Fact]
    public async Task ClearingTheReceiptPrinter_IsRecordedWithNewNull()
    {
        using var client = Admin();
        var kasse = await CreateKasse(client);
        var printer = await ReceiptPrinter(Unique("Bondrucker"));
        using var chosen = await SetPrinter(client, kasse, kasse.ETag, printer.Id);
        using var cleared = await SetPrinter(client, kasse, chosen.Headers.ETag!.Tag, null);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);

        using var historyResponse = await client.GetAsync($"{Url}/{kasse.Id}/history");
        var latest = (await ReadJson(historyResponse)).EnumerateArray().First();

        var change = latest.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "receiptPrinter");
        Assert.Equal(printer.Name, change.GetProperty("old").GetString());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("new").ValueKind);
    }
}
