using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// <c>/api/printers</c> master data (feature 011, US1, T031): create, list, details with setup data, rename with <c>If-Match</c> and history.
/// Each test starts a new host and database, so "the first printer" is deterministic.
/// </summary>
public sealed class PrinterCrudTests : IDisposable
{
    private const string Url = "/api/printers";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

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

    private async Task<(Guid Id, string ETag, JsonElement Body)> Create(HttpClient client, string name, string model = "LW450")
    {
        var response = await client.PostAsync(Url, Json(new { name, model }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJson(response);
        return (body.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag, body);
    }

    private async Task<List<(DateTimeOffset At, string Event, string? Changes)>> HistoryOf(Guid printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var rows = await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == Kilian.Api.History.HistoryEntityType.Printer && e.EntityId == printerId)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .ToListAsync();
        return rows.Select(r => (At: r.OccurredAt, Event: r.Event.ToString(), Changes: (string?)r.Changes)).ToList();
    }

    [Fact]
    public async Task Create_ReturnsCreatedWithETagLocationAndNotSetUp()
    {
        using var client = Admin();
        using var response = await client.PostAsync(Url, Json(new { name = "Laden", model = "LW450" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.NotNull(response.Headers.Location);
        var body = await ReadJson(response);
        Assert.Equal(response.Headers.Location!.ToString(), $"/api/printers/{body.GetProperty("id").GetGuid():D}");
        Assert.Equal("Laden", body.GetProperty("name").GetString());
        Assert.Equal("LW450", body.GetProperty("model").GetString());
        Assert.Equal("label", body.GetProperty("type").GetString());
        Assert.Equal("notSetUp", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task FirstLabelPrinter_IsDefault_SecondIsNot()
    {
        using var client = Admin();
        var first = await Create(client, "Laden");
        var second = await Create(client, "Lager Keller");

        Assert.True(first.Body.GetProperty("isDefault").GetBoolean());
        Assert.False(second.Body.GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task Name_IsTrimmed()
    {
        using var client = Admin();
        var created = await Create(client, "   Lager  ");
        Assert.Equal("Lager", created.Body.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    public async Task Name_EmptyAfterTrim_IsRequired(string name)
    {
        using var client = Admin();
        using var response = await client.PostAsync(Url, Json(new { name, model = "LW450" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Name_Missing_IsRequired()
    {
        using var client = Admin();
        using var response = await client.PostAsync(Url, Json(new { model = "LW450" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Name_LongerThan60_IsTooLong_And60IsFine()
    {
        using var client = Admin();
        using var tooLong = await client.PostAsync(Url, Json(new { name = new string('x', 61), model = "LW450" }));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(tooLong), "name"));

        var exact = await Create(client, new string('y', 60));
        Assert.Equal(60, exact.Body.GetProperty("name").GetString()!.Length);
    }

    [Fact]
    public async Task Name_DuplicateIgnoringCase_Is409Duplicate()
    {
        using var client = Admin();
        await Create(client, "Laden");
        using var response = await client.PostAsync(Url, Json(new { name = "LADEN", model = "LW450" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Model_MissingIsRequired_UnknownIsInvalidValue()
    {
        using var client = Admin();
        using var missing = await client.PostAsync(Url, Json(new { name = "Laden" }));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(missing), "model"));

        using var unknown = await client.PostAsync(Url, Json(new { name = "Laden", model = "XY9000" }));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(["invalidValue"], Errors(await ReadJson(unknown), "model"));
    }

    [Fact]
    public async Task List_IsSortedByName()
    {
        using var client = Admin();
        await Create(client, "Lager Keller");
        await Create(client, "Laden");

        using var response = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var names = (await ReadJson(response)).EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["Laden", "Lager Keller"], names);
    }

    [Fact]
    public async Task Details_AsAdmin_CarriesSetupDataWithInstallCommand()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");
        var id = created.Id;

        using var response = await client.GetAsync($"{Url}/{id:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        var body = await ReadJson(response);
        var setup = body.GetProperty("setup");

        Assert.Equal(id, setup.GetProperty("printerId").GetGuid());
        Assert.Equal(KilianFactory.TenantId, setup.GetProperty("tenantId").GetString());
        Assert.Equal(PrinterApi.ConnectorClientId, setup.GetProperty("connectorClientId").GetString());
        Assert.Equal($"api://{KilianFactory.ClientId}/.default", setup.GetProperty("kilianScope").GetString());
        Assert.Equal(PrinterApi.PublicBaseUrl, setup.GetProperty("kilianBaseUrl").GetString());

        var command = setup.GetProperty("installCommand").GetString()!;
        Assert.Contains($"-PrinterId {id:D}", command);
        Assert.Contains($"-KilianBaseUrl {PrinterApi.PublicBaseUrl}", command);
        Assert.Contains($"-TenantId {KilianFactory.TenantId}", command);
        Assert.Contains($"-KilianClientId {KilianFactory.ClientId}", command);
        Assert.Contains($"-ConnectorClientId {PrinterApi.ConnectorClientId}", command);
        Assert.Contains("-PrinterName \"<Druckerwarteschlange>\"", command);
    }

    [Fact]
    public async Task Details_UnknownId_Is404()
    {
        using var client = Admin();
        using var response = await client.GetAsync($"{Url}/{Guid.NewGuid():D}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Rename_WithIfMatch_ChangesNameAndETag()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");

        using var response = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", created.ETag, Json(new { name = "Laden Nord", model = "LW450" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(created.ETag, response.Headers.ETag!.Tag);
        Assert.Equal("Laden Nord", (await ReadJson(response)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Rename_StaleIfMatch_Is412()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");
        using var first = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", created.ETag, Json(new { name = "Eins", model = "LW450" }));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var stale = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", created.ETag, Json(new { name = "Zwei", model = "LW450" }));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task Rename_WithoutIfMatch_Is428()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");
        using var response = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", null, Json(new { name = "Eins", model = "LW450" }));
        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Rename_ChangingModel_IsNotChangeable()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");
        using var response = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", created.ETag, Json(new { name = "Laden", model = "XY9000" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notChangeable"], Errors(await ReadJson(response), "model"));
    }

    [Fact]
    public async Task Rename_ToDuplicateName_Is409Duplicate()
    {
        using var client = Admin();
        await Create(client, "Laden");
        var other = await Create(client, "Lager");
        using var response = await Send(client, HttpMethod.Put, $"{Url}/{other.Id:D}", other.ETag, Json(new { name = "LADEN", model = "LW450" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_And_Rename_WriteHistoryEntries()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");
        using var renamed = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", created.ETag, Json(new { name = "Laden Nord", model = "LW450" }));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var history = await HistoryOf(created.Id);
        Assert.Collection(
            history,
            entry => Assert.Equal("Created", entry.Event),
            entry =>
            {
                Assert.Equal("Changed", entry.Event);
                Assert.Contains("\"name\"", entry.Changes);
                Assert.Contains("Laden Nord", entry.Changes);
            });
    }

    [Fact]
    public async Task Rename_WithSameName_WritesNoHistoryAndKeepsETag()
    {
        using var client = Admin();
        var created = await Create(client, "Laden");
        using var response = await Send(client, HttpMethod.Put, $"{Url}/{created.Id:D}", created.ETag, Json(new { name = "Laden", model = "LW450" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(created.ETag, response.Headers.ETag!.Tag);
        Assert.Single(await HistoryOf(created.Id));
    }

    [Fact]
    public async Task CreateTsp143_IsAReceiptPrinter_AndNeverTheDefault_EvenAsTheFirstPrinter()
    {
        using var client = Admin();
        var receipt = await Create(client, "Bondrucker", "TSP143");

        Assert.Equal("TSP143", receipt.Body.GetProperty("model").GetString());
        Assert.Equal("receipt", receipt.Body.GetProperty("type").GetString());
        Assert.False(receipt.Body.GetProperty("isDefault").GetBoolean());
        using var details = await client.GetAsync($"{Url}/{receipt.Id:D}");
        Assert.False((await ReadJson(details)).GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task FirstLw450_AfterATsp143_BecomesTheDefault()
    {
        using var client = Admin();
        await Create(client, "Bondrucker", "TSP143");
        var label = await Create(client, "Laden");
        var second = await Create(client, "Lager Keller");

        Assert.True(label.Body.GetProperty("isDefault").GetBoolean());
        Assert.False(second.Body.GetProperty("isDefault").GetBoolean());
    }
}
