using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.IntegrationTests.Labels;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// <c>DELETE /api/printers/{id}</c> (feature 011, US4, T068; contracts/openapi.yaml deletePrinter, research R3, R5, R7): the default rule, the
/// cascade of the state and the history (FR-005a), the credential store and the connections, and a pending job that is never routed elsewhere.
/// </summary>
public sealed class PrinterDeleteTests : IDisposable
{
    private const string Url = "/api/printers";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterDeleteTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private TestPrinterCredentials Store => _factory.Services.GetRequiredService<TestPrinterCredentials>();

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static string PrinterUrl(Guid id) => $"{Url}/{id:D}";

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync(PrinterUrl(id));
        return response.Headers.ETag!.Tag;
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string? ifMatch) => Send(client, HttpMethod.Delete, PrinterUrl(id), ifMatch);

    /// <summary>Uploads a generated certificate through the API, so the credential store has the printer's entry.</summary>
    private async Task UploadCertificate(Guid id)
    {
        using var admin = Admin();
        var body = new StringContent(
            JsonSerializer.Serialize(new { certificate = Convert.ToBase64String(TestCertificates.Der(TestCertificates.Create(id, now: _factory.Time.GetUtcNow()))) }),
            Encoding.UTF8,
            "application/json");
        using var response = await Send(admin, HttpMethod.Put, $"{PrinterUrl(id)}/certificate", await ETagOf(admin, id), body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string StoreName(Guid id) => $"kilian-printer-{id:D}";

    private async Task<bool> PrinterExists(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.Printers.AsNoTracking().AnyAsync(p => p.Id == id);
    }

    private async Task<bool> StateExists(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.PrinterStates.AsNoTracking().AnyAsync(s => s.PrinterId == id);
    }

    private async Task<int> HistoryCountOf(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.HistoryEntries.AsNoTracking().CountAsync(e => e.EntityType == HistoryEntityType.Printer && e.EntityId == id);
    }

    private TestLabelRelay Relay() => (TestLabelRelay)_factory.Services.GetRequiredService<ILabelRelay>();

    [Fact]
    public async Task DeleteNonDefault_Is204_AndRemovesTheStateTheHistoryAndTheStoreEntry()
    {
        var keep = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var doomed = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        await UploadCertificate(keep.Id);
        await UploadCertificate(doomed.Id);
        Assert.True(await HistoryCountOf(doomed.Id) > 0);
        using var admin = Admin();

        using var response = await Delete(admin, doomed.Id, await ETagOf(admin, doomed.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await PrinterExists(doomed.Id));
        Assert.False(await StateExists(doomed.Id));
        Assert.Equal(0, await HistoryCountOf(doomed.Id));
        Assert.DoesNotContain(Store.Last, k => k.DisplayName == StoreName(doomed.Id));
        Assert.Contains(Store.Last, k => k.DisplayName == StoreName(keep.Id));
        using var gone = await admin.GetAsync(PrinterUrl(doomed.Id));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.True(await PrinterExists(keep.Id));
    }

    [Fact]
    public async Task Delete_ClosesTheConnectionsOfThePrinter()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var doomed = await _api.SeedPrinter("Lager Keller", isDefault: false);
        _api.SetConnected(doomed.Id, true);
        using var admin = Admin();

        using var response = await Delete(admin, doomed.Id, await ETagOf(admin, doomed.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await Relay().IsConnectedAsync(doomed.Id, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteDefault_WithAnotherLabelPrinter_Is409DefaultPrinter_AndChangesNothing()
    {
        var def = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var admin = Admin();

        using var response = await Delete(admin, def.Id, await ETagOf(admin, def.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("defaultPrinter", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.True(await PrinterExists(def.Id));
        Assert.True(await StateExists(def.Id));
    }

    [Fact]
    public async Task DeleteTheLastLabelPrinter_Is204_AndNoDefaultRemains()
    {
        var only = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        using var admin = Admin();

        using var response = await Delete(admin, only.Id, await ETagOf(admin, only.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var list = await admin.GetAsync(Url);
        Assert.Empty((await ReadJson(list)).EnumerateArray());
    }

    [Fact]
    public async Task Delete_WithoutIfMatch_Is428_WithStaleIfMatch_Is412_Unknown_Is404()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var other = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var admin = Admin();

        using var missing = await Delete(admin, other.Id, null);
        using var stale = await Delete(admin, other.Id, "\"stale\"");
        using var unknown = await Delete(admin, Guid.CreateVersion7(), "\"any\"");

        Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.True(await PrinterExists(other.Id));
    }

    [Fact]
    public async Task Delete_ForAUser_Is403()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var other = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        using var admin = Admin();
        using var user = _factory.CreateClientAs(Caller.User);

        using var response = await Delete(user, other.Id, await ETagOf(admin, other.Id));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await PrinterExists(other.Id));
    }

    [Fact]
    public async Task Delete_WhenTheStoreFails_Is503_AndNothingIsDeleted()
    {
        await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var doomed = await _api.SeedPrinter("Lager Keller", isDefault: false, withCertificate: false);
        await UploadCertificate(doomed.Id);
        _api.SetConnected(doomed.Id, true);
        var historyBefore = await HistoryCountOf(doomed.Id);
        using var admin = Admin();
        var etag = await ETagOf(admin, doomed.Id);
        Store.Failure = new PrinterCredentialStoreException("Graph is down");

        using var response = await Delete(admin, doomed.Id, etag);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("identityProviderUnavailable", (await ReadJson(response)).GetProperty("code").GetString());
        Assert.True(await PrinterExists(doomed.Id));
        Assert.True(await StateExists(doomed.Id));
        Assert.Equal(historyBefore, await HistoryCountOf(doomed.Id));
        Assert.True(await Relay().IsConnectedAsync(doomed.Id, CancellationToken.None));

        Store.Failure = null;
        using var retry = await Delete(admin, doomed.Id, etag);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
    }

    [Fact]
    public async Task PendingJobOfTheDeletedPrinter_EndsAsNotReached_AndIsNeverRoutedToAnotherPrinter()
    {
        // The label API seeds "Laden" as the default printer, connected and ready: the "other printer" of this test.
        var labels = new LabelApi(_factory);
        var doomed = await _api.SeedPrinter("Lager Keller", isDefault: false);
        _api.SetConnected(doomed.Id, true);
        await _api.ReportState(doomed, PrinterReportedStatus.Ready);
        using var admin = Admin();
        var seed = await labels.SeedMasterData(admin);
        var article = await labels.CreateArticle(admin, seed);
        var jobId = Guid.NewGuid();
        var print = LabelApi.PrintFor(admin, doomed.Id, jobId, (article.Id, 1));
        await labels.WaitForStatus(jobId, LabelPrintStatus.Pending, print);

        using (var deleted = await Delete(admin, doomed.Id, await ETagOf(admin, doomed.Id)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        // The other printer's installation is not offered the job: its fetch is refused as for an unknown job.
        using (var otherInstallation = labels.Connector())
        {
            using var fetch = await LabelApi.Fetch(otherInstallation, jobId);
            Assert.Equal(HttpStatusCode.Gone, fetch.StatusCode);
        }

        _factory.Time.Advance(TimeSpan.FromSeconds(6));
        using var outcome = await print.WaitAsync(LabelApi.Patience);
        var body = await LabelApi.ReadJson(outcome);
        Assert.Equal("failed", body.GetProperty("outcome").GetString());
        Assert.Equal("notReached", body.GetProperty("reason").GetString());
        Assert.Empty(Relay().RingsFor(LabelApi.DefaultPrinterId));
        Assert.Equal(doomed.Id, (await labels.Job(jobId))!.PrinterId);
    }

    private static int _assetNumber = 2600;

    /// <summary>Makes a register choose the printer, directly in the database (the API field comes with feature 012, T037).</summary>
    private async Task<Guid> SeedRegisterWithPrinter(string name, Guid? printerId)
    {
        var location = await PosTestData.SeedLocationAsync(_factory, $"Lager {name}");
        var account = await PosTestData.SeedAssetAccountAsync(_factory, (short)(2000 + Interlocked.Increment(ref _assetNumber) % 1000));
        var register = await PosTestData.SeedRegisterAsync(_factory, location, account, name);
        await SetRegisterPrinter(register, printerId);
        return register;
    }

    private async Task SetRegisterPrinter(Guid registerId, Guid? printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Registers SET ReceiptPrinterId = {printerId} WHERE Id = {registerId}");
    }

    [Fact]
    public async Task DeleteReceiptPrinter_NamedByRegisters_Is409UsedByRegisters_WithTheirNames_AndChangesNothing()
    {
        var receipt = await _api.SeedPrinter("Bondrucker", isDefault: false, withCertificate: false, model: PrinterModel.TSP143);
        await SeedRegisterWithPrinter("Kasse A", receipt.Id);
        await SeedRegisterWithPrinter("Kasse B", receipt.Id);
        await SeedRegisterWithPrinter("Kasse C", null);
        using var admin = Admin();

        using var response = await Delete(admin, receipt.Id, await ETagOf(admin, receipt.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("usedByRegisters", problem.GetProperty("code").GetString());
        var names = problem.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).Order().ToArray();
        Assert.Equal(["Kasse A", "Kasse B"], names);
        Assert.True(await PrinterExists(receipt.Id));
        Assert.True(await StateExists(receipt.Id));
    }

    [Fact]
    public async Task DeleteReceiptPrinter_AfterTheRegistersChoseAnother_Is204()
    {
        var receipt = await _api.SeedPrinter("Bondrucker", isDefault: false, withCertificate: false, model: PrinterModel.TSP143);
        var other = await _api.SeedPrinter("Bondrucker 2", isDefault: false, withCertificate: false, model: PrinterModel.TSP143);
        var first = await SeedRegisterWithPrinter("Kasse A", receipt.Id);
        var second = await SeedRegisterWithPrinter("Kasse B", receipt.Id);
        await SetRegisterPrinter(first, other.Id);
        await SetRegisterPrinter(second, null);
        using var admin = Admin();

        using var response = await Delete(admin, receipt.Id, await ETagOf(admin, receipt.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await PrinterExists(receipt.Id));
        Assert.True(await PrinterExists(other.Id));
    }
}
