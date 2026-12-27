using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Kilian.Api.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Receipts;

/// <summary>
/// Receipts of sales with lines on a Verrechnungskonto (feature 017, T065, T068; FR-043, research R12) built from the stored data: the marker
/// "V", a row of their own next to a real 0 % row, the gross amounts adding up to the total, the same on a manual reprint and a cancellation.
/// </summary>
public sealed class ReceiptClearingTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: true);
    private readonly PrinterApi _printers;

    public ReceiptClearingTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private sealed record Setup(Guid RegisterId, Guid SaleId);

    /// <summary>A cash sale of 12,00 € at 20 %, 3,00 € at 0 % and 5,00 € on a Verrechnungskonto with 10 % transaction discount: 18,00 €.</summary>
    private async Task<Setup> SellAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);

        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var donation = await SaleApi.SeedArticleAsync(_factory, 0m);
        var account = await PosTestData.SeedClearingAccountAsync(_factory, 3600);
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, account);
        var card = await PosTestData.SeedCommissionArticleAsync(_factory, category, SaleApi.UniqueName("Karte"));

        var id = Guid.CreateVersion7();
        var sale = SaleApi.Sale(id, SaleApi.Line(card, 1m, 5.00m), SaleApi.Line(candle, 1m, 12.00m), SaleApi.Line(donation, 1m, 3.00m));
        sale["discount"] = new JsonObject { ["kind"] = "percent", ["value"] = 10m };
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, register.RegisterId, sale);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {body}");
        return new Setup(register.RegisterId, id);
    }

    private async Task<ReceiptModel> LoadAsync(Guid transactionId, ReceiptCopyKind copy)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var model = await ReceiptModelLoader.LoadAsync(
            scope.ServiceProvider.GetRequiredService<KilianDbContext>(),
            scope.ServiceProvider.GetRequiredService<ShopClock>(),
            transactionId,
            copy,
            outage: false,
            CancellationToken.None);
        return model ?? throw new InvalidOperationException("The transaction has no fiscal receipt.");
    }

    private static void AssertRows(ReceiptModel model, decimal sign)
    {
        var document = ReceiptRenderer.Describe(model);
        Assert.Equal(["A", "D", "V"], document.TaxTable.Select(r => r.Marker));
        Assert.Equal([sign * 10.80m, sign * 2.70m, sign * 4.50m], document.TaxTable.Select(r => r.Gross));
        Assert.Equal(new ReceiptTaxRow("V", null, null, null, sign * 4.50m), document.TaxTable[2]);
        Assert.Equal(model.Total, document.TaxTable.Sum(r => r.Gross));
        Assert.Contains(document.Rows, r => r.Text.StartsWith("V Verrechnung (ohne USt)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ReceiptCopyKind.None)]
    [InlineData(ReceiptCopyKind.Copy)]
    public async Task TheOriginalAndAReprint_ShowTheVerrechnungRow(ReceiptCopyKind copy)
    {
        var setup = await SellAsync();

        var model = await LoadAsync(setup.SaleId, copy);

        Assert.Equal(["V", "A", "D"], model.Lines.Select(l => l.TaxMarker));
        Assert.Equal([null, 20m, 0m], model.Lines.Select(l => l.TaxRate));
        AssertRows(model, 1m);
    }

    [Fact]
    public async Task ACancellation_ShowsTheNegativeRow()
    {
        var setup = await SellAsync();
        var cancellation = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, setup.SaleId)}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = cancellation.ToString() }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        AssertRows(await LoadAsync(cancellation, ReceiptCopyKind.None), -1m);
    }

    [Fact]
    public async Task TheAutomaticPrintAndAManualReprint_AreSent()
    {
        var setup = await SellAsync();
        Task<int> SentAsync() => PosTestData.ScalarAsync<int>(
            _factory, "SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Outcome = 1", ("@t", setup.SaleId));
        async Task WaitForAsync(int sent)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await SentAsync() < sent)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Print {sent} was not sent.");
                await Task.Delay(100);
            }
        }

        await WaitForAsync(1);
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, setup.SaleId)}/receipt-prints",
            SaleApi.Content(new JsonObject { ["printId"] = Guid.CreateVersion7().ToString() }));

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await WaitForAsync(2);
    }
}
