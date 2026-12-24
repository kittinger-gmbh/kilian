using System.Net;
using System.Text.Json;
using Kilian.Api.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The fiskaltrust connection status (feature 012, T129; research R26; spec FR-047, FR-048): <c>GET /api/fiscal/connection</c> answers
/// <c>notConfigured | unknown | connected | unreachable | credentialsRejected</c> with the time of the last check. <c>?refresh=true</c> runs one echo at most
/// once a minute. The outcome is stored in <c>FiscalConnectionStates</c> by the echo and by every signing attempt of the worker. Neither the answer nor any
/// log line holds a secret. The cloud is <see cref="FakeFiscalCloud"/>; time is moved by the test.
/// </summary>
public sealed class FiscalConnectionTests
{
    private const string Path = "/api/fiscal/connection";

    private static KilianFactory NewFactory(params (string Key, string Value)[] extra)
    {
        var settings = new Dictionary<string, string?>(FiscalApi.ManualWorker);
        foreach (var (key, value) in extra)
        {
            settings[key] = value;
        }

        return FiscalApi.NewE2EFactory(autoPrint: false, extra: settings);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static Task<JsonElement> RefreshAsync(HttpClient client) => GetJsonAsync(client, $"{Path}?refresh=true");

    private static async Task<(Guid RegisterId, Guid ArticleId)> SeedAsync(KilianFactory factory)
    {
        var register = await SaleApi.SeedRegisterAsync(factory);
        return (register.RegisterId, await SaleApi.SeedArticleAsync(factory, 20m));
    }

    private static async Task RecordSaleAsync(KilianFactory factory, Guid registerId, Guid articleId)
    {
        using var client = factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, registerId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(articleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static string StatusOf(JsonElement answer) => answer.GetProperty("status").GetString()!;

    private static int CallsTo(FakeFiscalCloud cloud, string path) => cloud.Calls.Count(c => c.Path == path);

    // ------------------------------------------------------------------ the status

    [Fact]
    public async Task BeforeAnyCheck_TheStatusIsUnknownAndNothingIsSent()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);

        var answer = await GetJsonAsync(client, Path);

        Assert.Equal("unknown", StatusOf(answer));
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("lastEchoAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("httpStatus").ValueKind);
        Assert.False(answer.GetProperty("refreshed").GetBoolean());
        Assert.Empty(factory.Services.GetRequiredService<FakeFiscalCloud>().Calls);
    }

    [Fact]
    public async Task Refresh_RunsOneEchoAndReportsConnected()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);

        var answer = await RefreshAsync(client);

        Assert.Equal("connected", StatusOf(answer));
        Assert.True(answer.GetProperty("refreshed").GetBoolean());
        Assert.Equal(factory.Time.GetUtcNow(), answer.GetProperty("lastEchoAt").GetDateTimeOffset());
        Assert.Equal(200, answer.GetProperty("httpStatus").GetInt32());
        Assert.Equal(1, CallsTo(factory.Services.GetRequiredService<FakeFiscalCloud>(), "echo"));
    }

    [Fact]
    public async Task Refresh_RunsAtMostOneEchoAMinute()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var cloud = factory.Services.GetRequiredService<FakeFiscalCloud>();

        await RefreshAsync(client);
        factory.Time.Advance(TimeSpan.FromSeconds(59));
        var sooner = await RefreshAsync(client);

        Assert.Equal("connected", StatusOf(sooner));
        Assert.False(sooner.GetProperty("refreshed").GetBoolean());
        Assert.Equal(1, CallsTo(cloud, "echo"));

        factory.Time.Advance(TimeSpan.FromSeconds(2));
        var later = await RefreshAsync(client);

        Assert.True(later.GetProperty("refreshed").GetBoolean());
        Assert.Equal(2, CallsTo(cloud, "echo"));
    }

    [Fact]
    public async Task Unreachable_WhenTheCloudDoesNotAnswer()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        factory.Services.GetRequiredService<FakeFiscalCloud>().Mode = FakeFiscalCloudMode.Unreachable;

        var answer = await RefreshAsync(client);

        Assert.Equal("unreachable", StatusOf(answer));
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("httpStatus").ValueKind);
        Assert.True(answer.GetProperty("refreshed").GetBoolean());
    }

    [Fact]
    public async Task CredentialsRejected_WhenTheCloudAnswers401()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        factory.Services.GetRequiredService<FakeFiscalCloud>().Mode = FakeFiscalCloudMode.CredentialsRejected;

        var answer = await RefreshAsync(client);

        Assert.Equal("credentialsRejected", StatusOf(answer));
        Assert.Equal(401, answer.GetProperty("httpStatus").GetInt32());
    }

    [Fact]
    public async Task NotConfigured_WhenSigningIsOff_AndNothingIsSent()
    {
        using var factory = NewFactory(("Fiscal:Enabled", "false"));
        using var client = factory.CreateClientAs(Caller.Admin);

        var answer = await RefreshAsync(client);

        Assert.Equal("notConfigured", StatusOf(answer));
        Assert.False(answer.GetProperty("refreshed").GetBoolean());
        Assert.Empty(factory.Services.GetRequiredService<FakeFiscalCloud>().Calls);
    }

    [Fact]
    public async Task TheStoredOutcome_IsAnsweredWithoutAnotherEcho()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var cloud = factory.Services.GetRequiredService<FakeFiscalCloud>();
        cloud.Mode = FakeFiscalCloudMode.Unreachable;
        await RefreshAsync(client);

        var answer = await GetJsonAsync(client, Path);

        Assert.Equal("unreachable", StatusOf(answer));
        Assert.False(answer.GetProperty("refreshed").GetBoolean());
        Assert.Equal(1, CallsTo(cloud, "echo"));
    }

    // ------------------------------------------------------------------ access and secrets

    [Fact]
    public async Task OnlyAdminsWithFiscalManage_MayRead()
    {
        using var factory = NewFactory();
        using var user = factory.CreateClientAs(Caller.User);
        using var anonymous = factory.CreateClientAs(Caller.Anonymous);

        using var forbidden = await user.GetAsync(Path);
        using var unauthorized = await anonymous.GetAsync(Path);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task NeitherTheAnswerNorAnyLogLine_HoldsASecret()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = NewFactory();
        factory.LogProvider = logs;
        using var client = factory.CreateClientAs(Caller.Admin);
        factory.Services.GetRequiredService<FakeFiscalCloud>().Mode = FakeFiscalCloudMode.Unreachable;

        var body = await (await client.GetAsync($"{Path}?refresh=true")).Content.ReadAsStringAsync();
        var settings = await (await client.GetAsync("/api/fiscal/settings")).Content.ReadAsStringAsync();

        // The base URL is a plain setting (the HTTP client logs the host of each call), so only the three values that are secrets are checked in the logs.
        string[] secrets = [FakeFiscalCloud.AccessToken, FakeFiscalCloud.CashBoxId, FakeFiscalCloud.PosSystemId, FakeFiscalCloud.BaseUrl];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, body);
            Assert.DoesNotContain(secret, settings);
        }

        foreach (var secret in secrets.Where(s => s != FakeFiscalCloud.BaseUrl))
        {
            Assert.DoesNotContain(logs.Entries, entry => entry.Text.Contains(secret, StringComparison.Ordinal) || entry.Values.Values.Any(v => v.Contains(secret, StringComparison.Ordinal)));
        }
    }

    // ------------------------------------------------------------------ the settings, the signing attempts and the register list

    [Fact]
    public async Task TheStatusInTheFiscalSettings_IsTheStoredOutcome()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        factory.Services.GetRequiredService<FakeFiscalCloud>().Mode = FakeFiscalCloudMode.CredentialsRejected;
        await RefreshAsync(client);

        var settings = await GetJsonAsync(client, "/api/fiscal/settings");

        Assert.Equal("credentialsRejected", settings.GetProperty("fiscalConnection").GetProperty("status").GetString());
        Assert.Equal(401, settings.GetProperty("fiscalConnection").GetProperty("httpStatus").GetInt32());
    }

    [Fact]
    public async Task ASigningAttempt_ChangesTheStatus()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var cloud = factory.Services.GetRequiredService<FakeFiscalCloud>();
        using var client = factory.CreateClientAs(Caller.Admin);
        var seed = await SeedAsync(factory);
        await RecordSaleAsync(factory, seed.RegisterId, seed.ArticleId);

        cloud.Mode = FakeFiscalCloudMode.Unreachable;
        await api.Worker.RunPassAsync(CancellationToken.None);
        Assert.Equal("unreachable", StatusOf(await GetJsonAsync(client, Path)));

        cloud.Mode = FakeFiscalCloudMode.Ok;
        api.Worker.RetryNow();
        await api.Worker.RunPassAsync(CancellationToken.None);

        var answer = await GetJsonAsync(client, Path);
        Assert.Equal("connected", StatusOf(answer));
        Assert.Equal(201, answer.GetProperty("httpStatus").GetInt32());
        Assert.Equal(0, CallsTo(cloud, "echo"));
    }

    [Fact]
    public async Task TheRegisterList_WarnsWhileTheConnectionIsDown()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClientAs(Caller.Admin);
        var seed = await SeedAsync(factory);
        factory.Services.GetRequiredService<FakeFiscalCloud>().Mode = FakeFiscalCloudMode.Unreachable;

        await RefreshAsync(client);
        var down = await GetJsonAsync(client, "/api/registers");
        var warning = down.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == seed.RegisterId).GetProperty("fiscal").GetProperty("connectionWarning");
        Assert.True(warning.GetBoolean());

        factory.Services.GetRequiredService<FakeFiscalCloud>().Mode = FakeFiscalCloudMode.Ok;
        factory.Time.Advance(TimeSpan.FromMinutes(2));
        await RefreshAsync(client);
        var up = await GetJsonAsync(client, "/api/registers");
        var fiscal = up.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == seed.RegisterId).GetProperty("fiscal");
        Assert.True(!fiscal.TryGetProperty("connectionWarning", out var cleared) || cleared.ValueKind == JsonValueKind.Null);
    }
}
