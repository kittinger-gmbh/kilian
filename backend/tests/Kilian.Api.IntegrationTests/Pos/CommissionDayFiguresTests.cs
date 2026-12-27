using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Receipts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Amounts on a Verrechnungskonto in the day figures, the transaction details, the stored closing and the day report (feature 017, T064,
/// T067, T068; FR-042, research R6).
/// </summary>
public sealed class CommissionDayFiguresTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);

    public void Dispose() => _factory.Dispose();

    private sealed record Setup(Guid RegisterId, Guid Candle, Guid Card);

    private async Task<Setup> SeedAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var account = await PosTestData.SeedClearingAccountAsync(_factory, 3700);
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, account);
        return new Setup(
            register.RegisterId,
            await SaleApi.SeedArticleAsync(_factory, 20m),
            await PosTestData.SeedCommissionArticleAsync(_factory, category, SaleApi.UniqueName("Karte")));
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private async Task<JsonElement> SellAsync(Guid registerId, params JsonObject[] lines)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, registerId, SaleApi.Sale(Guid.CreateVersion7(), lines));
        return await ReadAsync(response, HttpStatusCode.Created);
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.GetAsync(url);
        return await ReadAsync(response, HttpStatusCode.OK);
    }

    private async Task<JsonElement> FiguresAsync(Guid registerId) =>
        (await GetAsync($"/api/pos/registers/{registerId}/overview")).GetProperty("day").GetProperty("figures");

    private static decimal? Money(JsonElement element, string name) =>
        element.GetProperty(name) is { ValueKind: JsonValueKind.Number } value ? value.GetDecimal() : null;

    private async Task<JsonElement> CloseAsync(Guid registerId)
    {
        var (balance, _, _) = await PosTestData.StateAsync(_factory, registerId);
        var last = await PosTestData.ScalarAsync<int>(
            _factory, "SELECT ISNULL(MAX(Number), 0) FROM RegisterTransactions WHERE RegisterId = @r AND DayId IS NOT NULL", ("@r", registerId));
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"/api/pos/registers/{registerId}/closings",
            SaleApi.Content(new JsonObject { ["counted"] = balance, ["expectedLastNumber"] = last }));
        return await ReadAsync(response, HttpStatusCode.Created);
    }

    private async Task<DayReportData> DayReportAsync(Guid registerId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var closing = await db.RegisterDayClosings.AsNoTracking().SingleAsync(c => c.RegisterId == registerId);
        var date = await db.RegisterDays.AsNoTracking().Where(d => d.Id == closing.DayId).Select(d => d.Date).SingleAsync();
        var model = await scope.ServiceProvider.GetRequiredService<DayReportService>().LoadModelAsync(closing, date, "Kassa", CancellationToken.None);
        return model.DayReport!;
    }

    [Fact]
    public async Task AMixedDay_ShowsTheVerrechnungAmountApartFromTurnover_InFiguresDetailsClosingAndReport()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(setup.Candle, 1m, 12.00m), SaleApi.Line(setup.Card, 1m, 5.00m));

        var figures = await FiguresAsync(setup.RegisterId);

        Assert.Equal(5.00m, Money(figures, "clearingTotal"));
        Assert.Equal(12.00m, Money(figures, "grossTurnover"));
        Assert.Equal(17.00m, Money(figures, "cashTurnover"));
        Assert.Equal(17.00m, Money(figures, "expectedBalance"));
        Assert.Equal(12.00m, Assert.Single(figures.GetProperty("taxTotals").EnumerateArray()).GetProperty("gross").GetDecimal());
        // The register's running total keeps including it (FR-044).
        Assert.Equal((17.00m, 1, 17.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        var details = await GetAsync($"{SaleApi.TransactionUrl(setup.RegisterId, sale.GetProperty("id").GetGuid())}");
        Assert.Equal(5.00m, Money(details, "clearingTotal"));
        Assert.Equal(17.00m, Money(details, "total"));

        var closing = await CloseAsync(setup.RegisterId);

        Assert.Equal(5.00m, Money(closing.GetProperty("figures"), "clearingTotal"));
        var report = await DayReportAsync(setup.RegisterId);
        Assert.Equal((12.00m, 5.00m), (report.GrossTurnover, report.ClearingTotal));
    }

    [Fact]
    public async Task ADayAndAClosingWithoutSuchLines_HaveNoClearingTotal_AlsoWhenStoredEarlier()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup.RegisterId, SaleApi.Line(setup.Candle, 1m, 12.00m));

        Assert.Null(Money(await FiguresAsync(setup.RegisterId), "clearingTotal"));
        Assert.Null(Money(await GetAsync(SaleApi.TransactionUrl(setup.RegisterId, sale.GetProperty("id").GetGuid())), "clearingTotal"));
        await CloseAsync(setup.RegisterId);
        // A snapshot written before this feature has no such member at all.
        await PosTestData.ExecuteAsync(
            _factory, """UPDATE RegisterDayClosings SET Figures = REPLACE(Figures, '"clearingTotal":null,', '') WHERE RegisterId = @r""", ("@r", setup.RegisterId));
        Assert.DoesNotContain(
            "clearingTotal",
            await PosTestData.ScalarAsync<string>(_factory, "SELECT Figures FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId)),
            StringComparison.Ordinal);

        var listed = Assert.Single((await GetAsync($"/api/pos/registers/{setup.RegisterId}/closings")).GetProperty("items").EnumerateArray());

        Assert.Null(Money(listed.GetProperty("figures"), "clearingTotal"));
        Assert.Null((await DayReportAsync(setup.RegisterId)).ClearingTotal);
    }
}
