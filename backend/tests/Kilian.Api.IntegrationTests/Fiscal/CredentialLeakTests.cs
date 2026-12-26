using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The secret scan of the fiskaltrust credentials (feature 012, T111; spec FR-008, SC-008, plan Principle IV): after a full fiscal scenario (a cash sale, a card sale settled
/// by polling, the signing and printing of both, the connection status, the register's fiscal state, the transaction details and a DEP export request) the access token, the
/// cashbox id and the queue's encryption key (<c>EncryptionKeyBase64</c> of the status journal, spike S1) appear in no table column, no API response and no captured log record
/// at any level. The card's last four digits appear in no captured log record. The fake cloud serves the encryption key in its status journal answer, so the probe really
/// receives it. Written as a scan of what the app stores and returns, not as a review of the code.
/// </summary>
public sealed class CredentialLeakTests : IDisposable
{
    private const string Token = FakeFiscalCloud.AccessToken;
    private const string CashBoxId = FakeFiscalCloud.CashBoxId;
    private const string EncryptionKey = FakeFiscalCloud.EncryptionKeyBase64;

    /// <summary>
    /// The card's last four digits (the fake SumUp card). Four digits turn up by chance, so <see cref="HoldsCardLast4"/> ignores them
    /// inside a GUID (row ids, DataProtection key ids), inside a longer hex or decimal number and as a duration.
    /// </summary>
    private const string CardLast4 = "4242";
    private static readonly Regex GuidLike = new(@"[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}", RegexOptions.CultureInvariant);
    private static readonly Regex CardLast4Alone = new(
        @"(?<![0-9A-Fa-f]|[0-9][.,]|Ms=)4242(?![0-9A-Fa-f]|[.,][0-9]| ?ms\b)", RegexOptions.CultureInvariant);

    private static bool HoldsCardLast4(string text) => CardLast4Alone.IsMatch(GuidLike.Replace(text, " "));

    private static readonly (string Name, string Value)[] Secrets =
    [
        ("token", Token),
        ("cashbox", CashBoxId),
        ("encryptionKey", EncryptionKey),
    ];

    private readonly KilianFactory _factory;
    private readonly CardPaymentApi _api;
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    /// <summary>The bodies of every API response the scenario received (kept for the scan).</summary>
    private readonly List<string> _responses = [];

    public CredentialLeakTests()
    {
        _factory = FiscalApi.NewE2EFactory(autoPrint: true, extra: new Dictionary<string, string?> { ["CardPayments:SweepIntervalSeconds"] = "0" });
        _factory.LogProvider = new CapturingLoggerProvider();
        _api = new CardPaymentApi(_factory);
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private IEnumerable<CapturedLog> Logs => ((CapturingLoggerProvider)_factory.LogProvider!).Entries;

    private static string AllText(CapturedLog log) => log.Text + " " + string.Join(' ', log.Values.Select(v => v.Key + "=" + v.Value));

    private void Keep(string body) => _responses.Add(body);

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private async Task WaitForAsync(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    /// <summary>A register in operation with a connected printer, the way the card payment fiscal tests seed it.</summary>
    private async Task<CardPaymentApi.Setup> SeedAsync()
    {
        var setup = await _api.SeedAsync();
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", setup.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        return setup;
    }

    /// <summary>Connects a spare register to a fiskaltrust queue (<c>PUT .../fiscal/queue</c>): the queue probe sends the echo and the status journal, which carries the key.</summary>
    private async Task ConnectSpareRegisterAsync()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var current = await admin.GetAsync($"/api/registers/{registerId:D}");
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/registers/{registerId:D}/fiscal/queue")
        {
            Content = SaleApi.Content(new JsonObject { ["queueId"] = Guid.NewGuid().ToString() }),
        };
        request.Headers.TryAddWithoutValidation("If-Match", current.Headers.ETag!.Tag);
        using var connected = await admin.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
        Keep(await connected.Content.ReadAsStringAsync());
    }

    /// <summary>Runs the scenario: a cash sale and a card sale, both signed; the reads of the register, the connection and the export request.</summary>
    private async Task<(CardPaymentApi.Setup Setup, Guid CashSale, Guid CardSale)> RunScenarioAsync()
    {
        var setup = await SeedAsync();
        await ConnectSpareRegisterAsync();

        // A cash sale, recorded in the point of sale.
        var cashSale = Guid.CreateVersion7();
        using (var user = _factory.CreateClientAs(Caller.User))
        {
            using var sold = await SaleApi.RecordAsync(user, setup.RegisterId, SaleApi.Sale(cashSale, SaleApi.Line(setup.ArticleId, 2, 9.90m)));
            Assert.True(sold.IsSuccessStatusCode, $"The cash sale was refused: {(int)sold.StatusCode}");
            Keep(await sold.Content.ReadAsStringAsync());
        }

        // A card sale, settled by polling (the fake SumUp client completes it on the clock).
        var cardSale = Guid.CreateVersion7();
        using (var started = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(cardSale, setup.ArticleId, 27.30m)))
        {
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);
            Keep(await started.Content.ReadAsStringAsync());
        }

        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (poll, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", poll.GetProperty("status").GetString());
        Keep(poll.GetRawText());

        // Both sales are signed by the worker and the card sale is printed.
        foreach (var sale in new[] { cashSale, cardSale })
        {
            var saleId = sale;
            await WaitForAsync(async () => await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", saleId)) == 1);
        }

        // The status of the connection: the echo and the status journal, which carries the encryption key in clear.
        using (var admin = _factory.CreateClientAs(Caller.Admin))
        {
            using var connection = await admin.GetAsync("/api/fiscal/connection");
            Assert.Equal(HttpStatusCode.OK, connection.StatusCode);
            Keep(await connection.Content.ReadAsStringAsync());

            foreach (var path in new[]
                     {
                         $"/api/registers/{setup.RegisterId:D}/fiscal",
                         "/api/fiscal/settings",
                         $"/api/registers/{setup.RegisterId:D}/fiscal/special-receipts",
                         $"/api/registers/{setup.RegisterId:D}",
                     })
            {
                using var read = await admin.GetAsync(path);
                Keep(await read.Content.ReadAsStringAsync());
            }
        }

        using (var user = _factory.CreateClientAs(Caller.User))
        {
            foreach (var sale in new[] { cashSale, cardSale })
            {
                using var detail = await user.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, sale));
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                Keep(await detail.Content.ReadAsStringAsync());
            }

            using var registers = await user.GetAsync("/api/registers");
            Keep(await registers.Content.ReadAsStringAsync());
        }

        // A DEP export request and its mark as done: the export rows and the history carry the period only.
        var today = PosTestData.Today(_factory);
        var period = new JsonObject { ["from"] = today.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["to"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        using (var admin = _factory.CreateClientAs(Caller.Admin))
        {
            using var request = await admin.PostAsync($"/api/registers/{setup.RegisterId:D}/fiscal/exports", SaleApi.Content(period));
            Keep(await request.Content.ReadAsStringAsync());
            using var done = await admin.PostAsync($"/api/registers/{setup.RegisterId:D}/fiscal/exports/done", SaleApi.Content(period));
            Keep(await done.Content.ReadAsStringAsync());
        }

        return (setup, cashSale, cardSale);
    }

    /// <summary>
    /// Scans every column of every table of the database for the needles. Text columns are compared as text (case ignored, a GUID in any case), binary columns
    /// as their UTF-8 and UTF-16 bytes. Returns the <c>table.column</c> names that hold a needle, never the values.
    /// </summary>
    private async Task<List<string>> ScanDatabaseAsync()
    {
        var columns = new List<(string Table, string Column, string Type)>();
        await using (var connection = new SqlConnection(_factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add(($"[{reader.GetString(0)}].[{reader.GetString(1)}]", reader.GetString(2), reader.GetString(3)));
            }
        }

        var hits = new List<string>();
        foreach (var (table, column, type) in columns)
        {
            var binary = type is "varbinary" or "binary" or "image" or "timestamp";
            var quoted = $"[{column.Replace("]", "]]", StringComparison.Ordinal)}]";
            var select = binary ? quoted : $"CAST({quoted} AS NVARCHAR(MAX))";

            await using var connection = new SqlConnection(_factory.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {select} FROM {table}";
            await using var reader = await command.ExecuteReaderAsync();
            var found = new HashSet<string>();
            while (await reader.ReadAsync())
            {
                if (reader.IsDBNull(0))
                {
                    continue;
                }

                foreach (var (name, value) in Secrets)
                {
                    var hit = binary
                        ? ContainsBytes((byte[])reader.GetValue(0), Encoding.UTF8.GetBytes(value)) || ContainsBytes((byte[])reader.GetValue(0), Encoding.Unicode.GetBytes(value))
                        : reader.GetString(0).Contains(value, StringComparison.OrdinalIgnoreCase);
                    if (hit)
                    {
                        found.Add(name);
                    }
                }
            }

            hits.AddRange(found.Select(name => $"{table}.{column} holds the {name}"));
        }

        return hits;
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    [Fact]
    public async Task AFullFiscalScenario_LeaksNoCredential_IntoAnyTableColumn()
    {
        var (setup, cashSale, cardSale) = await RunScenarioAsync();

        // Non-vacuity: the probe reached the status journal (which carries the key) and both sales were signed by the cloud.
        Assert.Contains(_fiscal.Cloud.Calls, call => call.Path == "journal");
        Assert.Equal(2, _fiscal.Cloud.Calls.Count(call => call.Path == "sign"));
        Assert.NotEqual(Guid.Empty, setup.RegisterId);
        Assert.NotEqual(cashSale, cardSale);

        var hits = await ScanDatabaseAsync();

        Assert.Empty(hits);
    }

    [Fact]
    public async Task AFullFiscalScenario_LeaksNoCredential_IntoAnyApiResponse()
    {
        await RunScenarioAsync();

        Assert.NotEmpty(_responses);
        foreach (var body in _responses)
        {
            foreach (var (name, value) in Secrets)
            {
                Assert.False(body.Contains(value, StringComparison.OrdinalIgnoreCase), $"An API response holds the {name}.");
            }
        }
    }

    [Fact]
    public async Task AFullFiscalScenario_LeaksNoCredential_IntoAnyCapturedLogRecord_AndNoCardDigits()
    {
        await RunScenarioAsync();

        // Non-vacuity: the sales and the connection were logged, so the scan reads real lines.
        Assert.Contains(Logs, log => log.Text.StartsWith("Fiscal cloud call ", StringComparison.Ordinal));
        Assert.Contains(Logs, log => log.Text.StartsWith("CardPaymentSettled ", StringComparison.Ordinal));

        Assert.All(Logs, log =>
        {
            var text = AllText(log);
            foreach (var (name, value) in Secrets)
            {
                Assert.False(text.Contains(value, StringComparison.OrdinalIgnoreCase), $"A log record ({log.Category}, {log.Level}) holds the {name}.");
            }

            Assert.False(HoldsCardLast4(text), $"A log record ({log.Category}, {log.Level}) holds the card's last four digits.");
        });
    }

    [Theory]
    [InlineData("Card ending 4242 paid", true)]
    [InlineData("CardLast4=4242", true)]
    [InlineData("card-4242.", true)]
    [InlineData("**** 4242", true)]
    [InlineData("key {9f1c2a7e-4242-4b1d-9c3e-0a1b2c3d4e5f} added", false)]
    [InlineData("Request finished - 200 112.4242ms", false)]
    [InlineData("answered 200 after 4242 ms", false)]
    [InlineData("ElapsedMs=4242", false)]
    [InlineData("order 142420", false)]
    public void TheCardDigitMatch_FindsALeak_AndIgnoresChanceDigits(string text, bool leak) => Assert.Equal(leak, HoldsCardLast4(text));

    [Fact]
    public async Task TheOptionsObject_NeverPrintsItsCredentials()
    {
        // The options are logged by name only (ToString is redacted); the validation message names the setting, never its value.
        var options = new FiscalCloudOptions
        {
            Enabled = true,
            BaseUrl = "https://possystem-api-sandbox.fiskaltrust.eu/v2",
            PosSystemId = "00000000-0000-0000-0000-0000000000f1",
            CashBoxId = CashBoxId,
            AccessToken = Token,
        };

        var text = options.ToString();

        Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
        Assert.DoesNotContain(CashBoxId, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(EncryptionKey, text, StringComparison.Ordinal);
    }
}
