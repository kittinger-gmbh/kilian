using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The DEP export, variant B (feature 012, T125; research R9, R26, spec FR-052): KILIAN does not create the DEP export (the fiskaltrust cloud cannot serve it, spike S1).
/// <c>requestFiscalExport</c> answers 409 <c>exportViaPortal</c>; <c>markFiscalExportDone</c> records an <c>externalPortal</c> export (period, person, time, no content) and
/// the reminder <c>exportDue</c> follows the last recorded one.
/// </summary>
public sealed class ExportTests : IAsyncLifetime
{
    private readonly KilianFactory _factory = FiscalApi.NewFactory();
    private Guid _registerId;

    public async Task InitializeAsync()
    {
        var register = await FiscalTestData.SeedFiscalizedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        _registerId = register.RegisterId;
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET CashBoxIdentification = 'KASSA-1' WHERE Id = @r", ("@r", _registerId));
    }

    public Task DisposeAsync()
    {
        _factory.Dispose();
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ helpers

    private static JsonObject Range(string from, string to) => new() { ["from"] = from, ["to"] = to };

    private async Task<HttpResponseMessage> PostAsync(string suffix, JsonNode body, Caller caller = Caller.Admin, Guid? register = null)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync($"/api/registers/{register ?? _registerId}/fiscal/exports{suffix}", SaleApi.Content(body));
    }

    private Task<HttpResponseMessage> RequestAsync(JsonNode body, Caller caller = Caller.Admin, Guid? register = null) => PostAsync(string.Empty, body, caller, register);

    private Task<HttpResponseMessage> MarkDoneAsync(JsonNode body, Caller caller = Caller.Admin, Guid? register = null) => PostAsync("/done", body, caller, register);

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private async Task<string[]> WarningsAsync()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"/api/registers/{_registerId}/fiscal");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Read(response)).GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToArray();
    }

    private async Task SeedExportAsync(DateOnly from, DateOnly to, byte status)
    {
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO FiscalExports (Id, RegisterId, [From], [To], Status, RequestedAt, RequestedById, RequestedByName, CompletedAt, ContentLength) " +
            "VALUES (@id, @r, @from, @to, @status, SYSDATETIMEOFFSET(), @by, N'Test', SYSDATETIMEOFFSET(), 10)",
            ("@id", Guid.NewGuid()), ("@r", _registerId), ("@from", from.ToDateTime(TimeOnly.MinValue)), ("@to", to.ToDateTime(TimeOnly.MinValue)), ("@status", status), ("@by", Guid.NewGuid()));
    }

    // ------------------------------------------------------------------ request: the export is made in the portal

    [Fact]
    public async Task RequestingAnExport_IsRefusedWith409ExportViaPortal_AndStoresNothing()
    {
        using var response = await RequestAsync(Range("2026-10-01", "2026-12-31"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("exportViaPortal", (await Read(response)).GetProperty("code").GetString());
        Assert.Equal(0, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM FiscalExports WHERE RegisterId = @r", [("@r", _registerId)]));
    }

    [Theory]
    [InlineData("""{"from":"2026-12-31","to":"2026-12-01"}""", "to", "beforeFrom")]
    [InlineData("""{"from":"31.12.2026","to":"2026-12-31"}""", "from", "invalidValue")]
    [InlineData("""{"to":"2026-12-31"}""", "from", "required")]
    [InlineData("""{"from":"2026-12-01","to":"2026-12-31","extra":1}""", "extra", "unknownProperty")]
    public async Task AnInvalidBody_IsRefusedWith400_OnBothEndpoints(string json, string field, string code)
    {
        using var request = await RequestAsync(JsonNode.Parse(json)!);
        using var done = await MarkDoneAsync(JsonNode.Parse(json)!);

        foreach (var response in new[] { request, done })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await Read(response)).GetProperty("errors").GetProperty(field)[0].GetString());
        }
    }

    [Fact]
    public async Task BothEndpoints_NeedFiscalManage_AndAnUnknownRegisterIs404()
    {
        var body = Range("2026-10-01", "2026-12-31");

        using var userRequest = await RequestAsync(body, Caller.User);
        using var userDone = await MarkDoneAsync(body, Caller.User);
        using var anonymousDone = await MarkDoneAsync(body, Caller.Anonymous);
        using var unknownRequest = await RequestAsync(body, register: Guid.NewGuid());
        using var unknownDone = await MarkDoneAsync(body, register: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, userRequest.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, userDone.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousDone.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownRequest.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownDone.StatusCode);
    }

    [Fact]
    public async Task ThePollAndDownloadEndpointsOfTheCloudVariantAreGone()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        var id = Guid.NewGuid();

        using var get = await client.GetAsync($"/api/registers/{_registerId}/fiscal/exports/{id}");
        using var content = await client.GetAsync($"/api/registers/{_registerId}/fiscal/exports/{id}/content");

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, content.StatusCode);
    }

    // ------------------------------------------------------------------ mark done

    [Fact]
    public async Task MarkingAnExportDone_Answers201ExternalPortal_WithoutContent_AndWritesAHistoryEntry()
    {
        using var response = await MarkDoneAsync(Range("2026-10-01", "2026-12-31"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal("externalPortal", body.GetProperty("status").GetString());
        Assert.Equal("2026-10-01", body.GetProperty("from").GetString());
        Assert.Equal("2026-12-31", body.GetProperty("to").GetString());
        Assert.Equal("Test Person", body.GetProperty("requested").GetProperty("by").GetString());
        Assert.Equal(JsonValueKind.String, body.GetProperty("completedAt").ValueKind);
        Assert.False(body.GetProperty("contentAvailable").GetBoolean());
        Assert.EndsWith($"/api/registers/{_registerId}/fiscal/exports/{id}", response.Headers.Location!.ToString());
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM FiscalExports WHERE Id = @e AND Status = 3 AND Content IS NULL", [("@e", id)]));
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM HistoryEntries WHERE EntityId = @r AND Changes LIKE '%depExport%'", [("@r", _registerId)]));
    }

    [Fact]
    public async Task ARangeOf400Days_IsRecorded_AndOf401DaysRefusedWithExportRange()
    {
        var from = new DateOnly(2026, 1, 1);
        using var ok = await MarkDoneAsync(Range("2026-01-01", from.AddDays(399).ToString("yyyy-MM-dd")));
        using var tooLong = await MarkDoneAsync(Range("2026-01-01", from.AddDays(400).ToString("yyyy-MM-dd")));

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, tooLong.StatusCode);
        Assert.Equal("exportRange", (await Read(tooLong)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ARegisterWithoutAQueue_IsRefusedAsNotFiscalized()
    {
        var plain = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");

        using var response = await MarkDoneAsync(Range("2026-10-01", "2026-12-31"), register: plain);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notFiscalized", (await Read(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task TheFiscalOverview_ListsTheMarkedExport()
    {
        (await MarkDoneAsync(Range("2026-10-01", "2026-12-31"))).Dispose();

        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"/api/registers/{_registerId}/fiscal");

        var exports = (await Read(response)).GetProperty("exports");
        Assert.Equal(1, exports.GetArrayLength());
        Assert.Equal("externalPortal", exports[0].GetProperty("status").GetString());
    }

    // ------------------------------------------------------------------ the reminder

    [Fact]
    public async Task ExportDue_IsWarnedUntilAnExportIsMarkedThatCoversTheLast92Days()
    {
        // The shop day can be a day ahead of UTC, so the covering export ends 90 days ago (due is more than 92 days).
        var today = DateOnly.FromDateTime(_factory.Time.GetUtcNow().UtcDateTime);
        await SeedExportAsync(today.AddDays(-200), today.AddDays(-93), status: 3);
        Assert.Contains("exportDue", await WarningsAsync());

        using var response = await MarkDoneAsync(Range(today.AddDays(-90).ToString("yyyy-MM-dd"), today.AddDays(-90).ToString("yyyy-MM-dd")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        Assert.DoesNotContain("exportDue", await WarningsAsync());
    }

    [Fact]
    public async Task ExportDue_AlsoFollowsAnEarlierReadyExport()
    {
        var today = DateOnly.FromDateTime(_factory.Time.GetUtcNow().UtcDateTime);
        await SeedExportAsync(today.AddDays(-200), today.AddDays(-93), status: 1);
        Assert.Contains("exportDue", await WarningsAsync());

        await SeedExportAsync(today.AddDays(-90), today.AddDays(-90), status: 1);

        Assert.DoesNotContain("exportDue", await WarningsAsync());
    }
}
