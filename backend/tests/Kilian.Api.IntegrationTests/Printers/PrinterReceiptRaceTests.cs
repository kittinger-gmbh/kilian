using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// Deleting a receipt printer against a register update that chooses it (feature 012, US3, T031; research R12): the delete check and the
/// register update both run under the application lock <c>printers</c> (the update in shared mode), so exactly one of them wins and no
/// register ever points to a deleted printer. The scenario runs 20 times.
/// </summary>
public sealed class PrinterReceiptRaceTests : IDisposable
{
    private const int Repetitions = 20;
    private const string Url = "/api/printers";
    private const string Registers = "/api/registers";

    private static int _assetNumber = 2300;

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterReceiptRaceTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static async Task<string> ETagOf(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string etag, string? json = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return request;
    }

    [Fact]
    public async Task DeleteOfAReceiptPrinter_ParallelWithARegisterChoosingIt_ExactlyOneWins_20Times()
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < Repetitions; i++)
        {
            var printer = await _api.SeedPrinter($"Bondrucker {i}", isDefault: false, withCertificate: false, model: PrinterModel.TSP143);
            var location = await PosTestData.SeedLocationAsync(_factory, $"Lager Race {i} {Guid.NewGuid():N}");
            var account = await PosTestData.SeedAssetAccountAsync(_factory, (short)(2000 + Interlocked.Increment(ref _assetNumber) % 1000));
            var name = $"Kasse Race {i} {Guid.NewGuid():N}";
            var register = await PosTestData.SeedRegisterAsync(_factory, location, account, name);
            var printerETag = await ETagOf(admin, $"{Url}/{printer.Id:D}");
            var registerETag = await ETagOf(admin, $"{Registers}/{register}");
            var body = JsonSerializer.Serialize(new { name, locationId = location, accountId = account, receiptPrinterId = printer.Id });

            var responses = await CategoryApi.Parallel(
                () => admin.SendAsync(Request(HttpMethod.Delete, $"{Url}/{printer.Id:D}", printerETag)),
                () => admin.SendAsync(Request(HttpMethod.Put, $"{Registers}/{register}", registerETag, body)));
            var (delete, update) = (responses[0], responses[1]);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            var printerExists = await db.Printers.AsNoTracking().AnyAsync(p => p.Id == printer.Id);
            var chosen = await db.Registers.AsNoTracking().Where(r => r.Id == register).Select(r => r.ReceiptPrinterId).SingleAsync();

            if (delete.StatusCode == HttpStatusCode.NoContent)
            {
                // The delete came first: the register update is refused (the printer is gone) and nothing points to it.
                Assert.Contains(update.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.BadRequest });
                Assert.False(printerExists);
                Assert.Null(chosen);
            }
            else
            {
                // The update came first: the delete is refused with the register's name.
                Assert.Equal(HttpStatusCode.OK, update.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
                using var problem = JsonDocument.Parse(await delete.Content.ReadAsStringAsync());
                Assert.Equal("usedByRegisters", problem.RootElement.GetProperty("code").GetString());
                Assert.Contains(name, problem.RootElement.GetProperty("names").EnumerateArray().Select(e => e.GetString()));
                Assert.True(printerExists);
                Assert.Equal(printer.Id, chosen);
            }

            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }
}
