using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Concurrency and blocking rules of the card payments (feature 013, US1, T038; research R9, spec FR-013, FR-014, FR-020): two registers that
/// share a terminal cannot both start; while a payment runs the register cannot close, reopen or be deactivated and the terminal cannot be
/// deactivated or deleted; an unclear payment blocks the shared terminal for the other register.
/// </summary>
public sealed class CardPaymentRaceTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentRaceTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
    }

    private static HttpRequestMessage WithIfMatch(HttpMethod method, string url, string etag, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return request;
    }

    [Fact]
    public async Task TwoRegistersSharingATerminal_StartingInParallel_OneIsCreated_TheOtherIsTerminalBusy_TwentyTimes()
    {
        for (var run = 0; run < 20; run++)
        {
            var first = await _api.SeedAsync();
            var second = await _api.SeedSharingAsync(first);

            var responses = await Task.WhenAll(
                _api.StartAsync(first.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), first.ArticleId, 9.00m)),
                _api.StartAsync(second.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), second.ArticleId, 8.00m)));

            var statuses = responses.Select(r => r.StatusCode).Order().ToArray();
            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], statuses);
            var refused = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("terminalBusy", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(refused)));
            Assert.Equal(1, await _api.Scalar<int>(
                "SELECT COUNT(*) FROM CardPayments WHERE TerminalId = @t AND [Status] IN (1, 2, 3, 4)", ("@t", first.TerminalId)));
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task ClosingTheDay_WhileAPaymentRuns_IsRefused_WithCardPaymentRunning()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory)));
        await _api.StartOkAsync(setup, 47.00m);
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/closings",
            Json(new JsonObject { ["counted"] = 0m, ["expectedLastNumber"] = 0 }));

        await AssertRefusedAsync(response, "cardPaymentRunning");
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task ReopeningTheDay_WhileAPaymentRuns_IsRefused_WithCardPaymentRunning()
    {
        var setup = await _api.SeedAsync();
        var dayId = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory), status: 2);
        var closingId = await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterDayClosings (Id, DayId, RegisterId, Counted, Expected, LastNumber, Figures, ClosedAt, ClosedById, ClosedByName) " +
            "VALUES (@id, @d, @r, 0.00, 0.00, 0, '{}', SYSDATETIMEOFFSET(), @by, 'Test')",
            ("@id", Guid.NewGuid()), ("@d", dayId), ("@r", setup.RegisterId), ("@by", Guid.NewGuid()));
        await _api.InsertPaymentAsync(setup, CardPaymentStatus.Running, _factory.Time.GetUtcNow(), checkoutId: "chk_reopen");
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/closings/{closingId}/reopen", null);

        await AssertRefusedAsync(response, "cardPaymentRunning");
        Assert.Equal(2, await _api.Scalar<byte>("SELECT [Status] FROM RegisterDays WHERE Id = @d", ("@d", dayId)));
    }

    [Fact]
    public async Task DeactivatingTheRegister_WhileAPaymentRuns_IsRefused_WithCardPaymentRunning()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var get = await admin.GetAsync($"/api/registers/{setup.RegisterId}");
        var etag = get.Headers.ETag!.Tag;

        using var response = await admin.SendAsync(WithIfMatch(
            HttpMethod.Put, $"/api/registers/{setup.RegisterId}/active", etag, Json(new JsonObject { ["isActive"] = false })));

        await AssertRefusedAsync(response, "cardPaymentRunning");
        Assert.True(await _api.Scalar<bool>("SELECT IsActive FROM Registers WHERE Id = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task DeactivatingAndDeletingTheTerminal_WhileAPaymentRuns_AreRefused_WithCardPaymentRunning()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var get = await admin.GetAsync($"/api/card-terminals/{setup.TerminalId}");
        var etag = get.Headers.ETag!.Tag;

        using var deactivate = await admin.SendAsync(WithIfMatch(
            HttpMethod.Put, $"/api/card-terminals/{setup.TerminalId}/active", etag, Json(new JsonObject { ["isActive"] = false })));
        using var delete = await admin.SendAsync(WithIfMatch(HttpMethod.Delete, $"/api/card-terminals/{setup.TerminalId}", etag));

        await AssertRefusedAsync(deactivate, "cardPaymentRunning");
        await AssertRefusedAsync(delete, "cardPaymentRunning");
    }

    [Fact]
    public async Task AnUnclearPayment_BlocksTheSharedTerminal_ForTheOtherRegister_UntilItIsFinal()
    {
        var kassa1 = await _api.SeedAsync();
        var kassa2 = await _api.SeedSharingAsync(kassa1);
        var unclear = await _api.InsertPaymentAsync(kassa1, CardPaymentStatus.Unclear, _factory.Time.GetUtcNow() - TimeSpan.FromMinutes(1), checkoutId: "chk_unclear");
        using var client = _factory.CreateClientAs(Caller.User);

        using var terminal = await client.GetAsync($"/api/pos/registers/{kassa2.RegisterId}/card-terminal");
        using var blocked = await _api.StartAsync(kassa2.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), kassa2.ArticleId, 5.00m));
        using var sameRegister = await _api.StartAsync(kassa1.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), kassa1.ArticleId, 5.00m));

        Assert.Equal("busyUnclear", (await CardPaymentApi.ReadAsync(terminal)).GetProperty("terminal").GetProperty("status").GetString());
        await AssertRefusedAsync(blocked, "terminalBusy");
        await AssertRefusedAsync(sameRegister, "cardPaymentRunning");
        Assert.Equal(0, await _api.PaymentRows(kassa2.RegisterId));

        // Resolved by an Admin (US2) or settled: the payment is final and the terminal is free.
        await PosTestData.ExecuteAsync(_factory, "UPDATE CardPayments SET [Status] = 9, EndedAt = SYSDATETIMEOFFSET() WHERE Id = @id", ("@id", unclear));
        using var free = await _api.StartAsync(kassa2.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), kassa2.ArticleId, 5.00m));
        Assert.Equal(HttpStatusCode.Created, free.StatusCode);
    }
}
