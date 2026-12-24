using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Labels;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The per-printer fake connector with receipt jobs (feature 012, T019): a TSP143 fake takes receipt jobs, records their pages and serves
/// them as PNG at <c>GET /api/test/printers/{id}/prints</c>, newest first; it refuses a job of the wrong kind for its model like the
/// real connector does (<c>printerError</c>); the existing fake state options apply.
/// </summary>
public sealed class FakeReceiptPrinterTests : IDisposable
{
    private readonly KilianFactory _factory;
    private readonly PrinterApi _printers;

    public FakeReceiptPrinterTests()
    {
        _factory = LabelApi.NewFakeConnectorFactory();
        _factory.Time.SetUtcNow(DateTimeOffset.UtcNow);
        _printers = new PrinterApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    // 8 x 2 dots: first row as given, second row all black.
    private static byte[] Page(byte firstRow = 0b10101010) => [(byte)'P', (byte)'4', (byte)'\n', (byte)'8', (byte)' ', (byte)'2', (byte)'\n', firstRow, 0xFF];

    private async Task<SeededPrinter> ConnectedPrinter(string name, PrinterModel model)
    {
        var printer = await _printers.SeedPrinter(name, model: model);
        _printers.SetConnected(printer.Id, true);
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        return printer;
    }

    private async Task<ReceiptPrintResult> PrintReceipt(Guid printerId, string documentName, params byte[][] pages)
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PrintJobService>();
        return await service.PrintReceiptAsync(Guid.NewGuid(), printerId, pages, documentName, "actor", CancellationToken.None);
    }

    private async Task<JsonElement> Prints(Guid printerId)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var response = await client.GetAsync($"/api/test/printers/{printerId:D}/prints");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("prints").Clone();
    }

    /// <summary>Decodes a 1-bit grayscale PNG data URL to (width, height, filtered scanlines).</summary>
    private static (int Width, int Height, byte[] Scanlines) DecodePng(string dataUrl)
    {
        const string prefix = "data:image/png;base64,";
        Assert.StartsWith(prefix, dataUrl);
        var png = Convert.FromBase64String(dataUrl[prefix.Length..]);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);

        int width = 0, height = 0;
        using var idat = new MemoryStream();
        var position = 8;
        while (position < png.Length)
        {
            var length = (png[position] << 24) | (png[position + 1] << 16) | (png[position + 2] << 8) | png[position + 3];
            var type = System.Text.Encoding.ASCII.GetString(png, position + 4, 4);
            var data = png.AsSpan(position + 8, length);
            if (type == "IHDR")
            {
                width = (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
                height = (data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7];
                Assert.Equal(1, data[8]); // bit depth
                Assert.Equal(0, data[9]); // grayscale
            }
            else if (type == "IDAT")
            {
                idat.Write(data);
            }

            position += 12 + length;
        }

        idat.Position = 0;
        using var inflate = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        return (width, height, raw.ToArray());
    }

    [Fact]
    public async Task Receipt_OnATsp143Fake_IsSent_AndItsPagesAreServedAsPng()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);

        var result = await PrintReceipt(printer.Id, "KILIAN B 2026-000042", Page(), Page(0b11110000));

        Assert.Equal("sent", result.Outcome);
        var prints = await Prints(printer.Id);
        var print = Assert.Single(prints.EnumerateArray());
        Assert.Equal("KILIAN B 2026-000042", print.GetProperty("documentName").GetString());
        Assert.True(DateTimeOffset.TryParse(print.GetProperty("time").GetString(), out var time));
        Assert.InRange(time, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        var pages = print.GetProperty("pages").EnumerateArray().Select(page => page.GetString()!).ToList();
        Assert.Equal(2, pages.Count);

        // PBM: 1 is black. PNG grayscale: 0 is black. So the bits are inverted; every scanline starts with filter type 0.
        var (width, height, scanlines) = DecodePng(pages[0]);
        Assert.Equal((8, 2), (width, height));
        Assert.Equal(new byte[] { 0, 0b01010101, 0, 0x00 }, scanlines);
        Assert.Equal(new byte[] { 0, 0b00001111, 0, 0x00 }, DecodePng(pages[1]).Scanlines);
    }

    [Fact]
    public async Task Prints_AreListedNewestFirst()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);

        Assert.Equal("sent", (await PrintReceipt(printer.Id, "first", Page())).Outcome);
        Assert.Equal("sent", (await PrintReceipt(printer.Id, "second", Page())).Outcome);

        var names = (await Prints(printer.Id)).EnumerateArray().Select(print => print.GetProperty("documentName").GetString()).ToList();
        Assert.Equal(["second", "first"], names);
    }

    [Fact]
    public async Task Prints_OfAnotherPrinter_AreNotMixedIn()
    {
        var one = await ConnectedPrinter("Bondrucker 1", PrinterModel.TSP143);
        var two = await ConnectedPrinter("Bondrucker 2", PrinterModel.TSP143);

        await PrintReceipt(one.Id, "eins", Page());

        Assert.Empty((await Prints(two.Id)).EnumerateArray());
        Assert.Empty((await Prints(Guid.NewGuid())).EnumerateArray());
    }

    [Fact]
    public async Task Receipt_FakeOffline_FailsWithPrinterOffline_AndRecordsNothing()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        _factory.Services.GetRequiredService<FakeLabelConnector>().SetState(printer.Id, FakePrinterState.Offline);

        var result = await PrintReceipt(printer.Id, "offline", Page());

        Assert.Equal("failed", result.Outcome);
        Assert.Equal("printerOffline", result.Reason);
        Assert.Empty((await Prints(printer.Id)).EnumerateArray());
    }

    [Fact]
    public async Task LabelJob_OnATsp143Fake_FailsWithPrinterError()
    {
        var printer = await ConnectedPrinter("Bondrucker", PrinterModel.TSP143);
        var jobId = Guid.NewGuid();
        var items = JsonSerializer.Serialize(new[] { new LabelSnapshotItem(Guid.NewGuid(), "4006381333931", 1.5m, 1) }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            db.PrintJobs.Add(new PrintJob
            {
                Id = jobId,
                Kind = PrintJobKind.Labels,
                PrinterId = printer.Id,
                ActorId = "actor",
                Items = items,
                ItemsHash = new byte[32],
                ArticleCount = 1,
                LabelCount = 1,
                CreatedAt = _factory.Time.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }

        _factory.Services.GetRequiredService<FakeLabelConnector>().Ring(printer.Id, jobId);

        var (status, reason) = await WaitForCompletion(jobId);
        Assert.Equal(LabelPrintStatus.Failed, status);
        Assert.Equal("printerError", reason);
        Assert.Empty((await Prints(printer.Id)).EnumerateArray());
    }

    private async Task<(LabelPrintStatus Status, string? Reason)> WaitForCompletion(Guid jobId)
    {
        var deadline = DateTime.UtcNow + LabelApi.Patience;
        while (true)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            var row = await db.PrintJobs.AsNoTracking().Where(job => job.Id == jobId).Select(job => new { job.Status, job.Reason }).FirstAsync();
            if (row.Status is LabelPrintStatus.Sent or LabelPrintStatus.Failed)
            {
                return (row.Status, row.Reason);
            }

            Assert.True(DateTime.UtcNow < deadline, $"Job {jobId} did not complete in time.");
            await Task.Delay(50);
        }
    }
}
