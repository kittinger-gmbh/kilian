using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The 48 h rule and the report of an outage (feature 012, T092; spec FR-020; research R6): <c>getRegisterFiscal</c> warns <c>outageOver48h</c> for an open outage older than 48 hours (or a stored
/// <c>0x04</c>) until "Ausfall gemeldet" is stamped; <c>PUT /api/registers/{id}/fiscal/outages/{outageId}/reported</c> is an idempotent stamp with a history entry; the register list carries
/// <c>outageReportDue</c> for the admin tile; and the log events of the alert (T023) use exactly the templates <c>FiscalOutage opened {RegisterId} {OutageId} {Kind}</c> and
/// <c>FiscalOutage ended {RegisterId} {OutageId}</c>.
/// </summary>
public sealed class OutageReportTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly CapturingLoggerProvider _logs = new();
    private readonly FiscalApi _fiscal;
    private readonly PrinterApi _printers;

    public OutageReportTests()
    {
        _factory.LogProvider = _logs;
        _fiscal = new FiscalApi(_factory);
        _printers = new PrinterApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private async Task<Guid> SeedRegisterAsync()
    {
        var id = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        await FiscalTestData.FiscalizeAsync(_factory, id);
        return id;
    }

    private async Task<JsonElement> FiscalAsync(Guid registerId)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"/api/registers/{registerId}/fiscal");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private async Task<HttpResponseMessage> ReportAsync(Guid registerId, Guid outageId, Caller caller = Caller.Admin)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PutAsync($"/api/registers/{registerId}/fiscal/outages/{outageId}/reported", null);
    }

    private async Task<JsonElement> TileAsync(Guid registerId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.GetAsync("/api/registers");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == registerId).GetProperty("fiscal").Clone();
    }

    /// <summary><c>outageReportDue</c> of the register's tile: <c>true</c> only when it is there and true (it is left out or <c>null</c> otherwise).</summary>
    private async Task<bool> ReportDueAsync(Guid registerId) =>
        (await TileAsync(registerId)) is { } tile && tile.TryGetProperty("outageReportDue", out var due) && due.ValueKind == JsonValueKind.True;

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    // ------------------------------------------------------------------ the 48 h warning

    [Fact]
    public async Task AnOpenOutageOlderThan48Hours_WarnsUntilItIsReported_AndTheTileSaysTheReportIsDue()
    {
        var register = await SeedRegisterAsync();
        var now = _factory.Time.GetUtcNow();
        var young = await FiscalTestData.SeedOutageAsync(_factory, register, now.AddHours(-47), endedAt: null);

        var fresh = await FiscalAsync(register);
        Assert.DoesNotContain("outageOver48h", fresh.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        Assert.False(fresh.GetProperty("outages")[0].GetProperty("over48h").GetBoolean());
        Assert.False(await ReportDueAsync(register));

        _factory.Time.Advance(TimeSpan.FromHours(2));

        var due = await FiscalAsync(register);
        Assert.Contains("outageOver48h", due.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        Assert.True(due.GetProperty("outages")[0].GetProperty("over48h").GetBoolean());
        Assert.True(await ReportDueAsync(register));

        using var reported = await ReportAsync(register, young);
        Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
        var after = await FiscalAsync(register);
        Assert.DoesNotContain("outageOver48h", after.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        Assert.NotEqual(JsonValueKind.Null, after.GetProperty("outages")[0].GetProperty("reported").ValueKind);
        Assert.False(await ReportDueAsync(register));
    }

    [Fact]
    public async Task AnEndedOutage_NeverWarns_EvenWhenItLastedLongerThan48Hours()
    {
        var register = await SeedRegisterAsync();
        var now = _factory.Time.GetUtcNow();
        await FiscalTestData.SeedOutageAsync(_factory, register, now.AddDays(-5), endedAt: now.AddDays(-1));

        var fiscal = await FiscalAsync(register);

        Assert.DoesNotContain("outageOver48h", fiscal.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
    }

    [Fact]
    public async Task AStoredStateBit0x04_WarnsForAnOpenOutage_WithoutTheTimeRule()
    {
        var register = await SeedRegisterAsync();
        await FiscalTestData.SeedOutageAsync(_factory, register, _factory.Time.GetUtcNow().AddHours(-1), endedAt: null);
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastState = @s WHERE RegisterId = @r", ("@r", register), ("@s", 0x4154_2000_0000_0004L));

        var fiscal = await FiscalAsync(register);

        Assert.Contains("outageOver48h", fiscal.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
    }

    // ------------------------------------------------------------------ the report

    [Fact]
    public async Task TheReport_IsAnIdempotentStamp_WithOneHistoryEntry()
    {
        var register = await SeedRegisterAsync();
        var outage = await FiscalTestData.SeedOutageAsync(_factory, register, _factory.Time.GetUtcNow().AddDays(-3), endedAt: null);

        using var first = await ReportAsync(register, outage);
        var firstAt = await Scalar<DateTimeOffset>("SELECT ReportedAt FROM FiscalOutages WHERE Id = @o", ("@o", outage));
        _factory.Time.Advance(TimeSpan.FromMinutes(5));
        using var second = await ReportAsync(register, outage);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(firstAt, await Scalar<DateTimeOffset>("SELECT ReportedAt FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE Id = @o AND ReportedById IS NOT NULL AND ReportedByName IS NOT NULL", ("@o", outage)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM HistoryEntries WHERE EntityId = @r AND Changes LIKE '%outageReported%'", ("@r", register)));
    }

    [Fact]
    public async Task TheReport_NeedsFiscalManage_AndAnOutageOfThatRegister()
    {
        var register = await SeedRegisterAsync();
        var other = await SeedRegisterAsync();
        var outage = await FiscalTestData.SeedOutageAsync(_factory, register, _factory.Time.GetUtcNow().AddHours(-1), endedAt: null);

        using var user = await ReportAsync(register, outage, Caller.User);
        using var anonymous = await ReportAsync(register, outage, Caller.Anonymous);
        using var wrongRegister = await ReportAsync(other, outage);
        using var unknown = await ReportAsync(register, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, user.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, wrongRegister.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE Id = @o AND ReportedAt IS NOT NULL", ("@o", outage)));
    }

    // ------------------------------------------------------------------ the log events of the alert

    [Fact]
    public async Task AnOutageThatOpensAndEnds_LogsTheTemplatesOfTheAlert()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: Kilian.Api.Printers.PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", setup.RegisterId), ("@p", printer.Id));
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        await _fiscal.SetFakeFiscalCloudAsync("deviceFailed");
        using var client = _factory.CreateClientAs(Caller.User);
        using var sale = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(article, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, sale.StatusCode);
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId)) == 1);
        var outage = await Scalar<Guid>("SELECT Id FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId));

        await _fiscal.SetFakeFiscalCloudAsync("ok");
        using var nullReceipt = await client.PostAsync(
            $"/api/registers/{setup.RegisterId}/special-receipts",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "null" }));
        Assert.Equal(HttpStatusCode.Created, nullReceipt.StatusCode);
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE Id = @o AND EndedAt IS NOT NULL", ("@o", outage)) == 1);

        var opened = Assert.Single(_logs.Entries, e => e.Values.GetValueOrDefault("{OriginalFormat}") == "FiscalOutage opened {RegisterId} {OutageId} {Kind}");
        Assert.Equal(setup.RegisterId.ToString(), opened.Values["RegisterId"], ignoreCase: true);
        Assert.Equal(outage.ToString(), opened.Values["OutageId"], ignoreCase: true);
        Assert.Equal("deviceFailed", opened.Values["Kind"]);
        var ended = Assert.Single(_logs.Entries, e => e.Values.GetValueOrDefault("{OriginalFormat}") == "FiscalOutage ended {RegisterId} {OutageId}");
        Assert.Equal(outage.ToString(), ended.Values["OutageId"], ignoreCase: true);
    }
}
