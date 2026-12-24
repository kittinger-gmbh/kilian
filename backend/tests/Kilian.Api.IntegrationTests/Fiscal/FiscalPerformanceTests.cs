using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Volume and performance checks of the fiscal signing (feature 012, T113; spec SC-001, SC-003, SC-004; research R26). One register has a year of sales (365 days of 150 sales each, all with fiscal
/// receipt, request and print rows), loaded by set-based SQL; on top of that:
/// <list type="bullet">
/// <item>the pick of the next receipt of a queue (the query of <see cref="FiscalRequestService.NextAsync"/>) is one seek on <c>IX_FiscalReceipts_Pending</c> (<c>(QueueId, Status, Number)</c>, filtered), with no scan and no sort;</item>
/// <item><c>getRegisterFiscal</c> and the register read (tile with <see cref="RegisterFiscalSummary"/>) answer in under one second;</item>
/// <item>the poll for <c>Queued</c> receipt prints reads only <c>IX_ReceiptPrints_Queued</c>, whatever the number of prints;</item>
/// <item>the catch-up of 100 pending receipts at 300 ms per sign call with the production pacing of 2,2 s (100 calls: about 4 minutes, run here on the virtual clock) keeps the order and the pacing;</item>
/// <item>two workers (replicas) never sign one queue at the same time and never sign an operation twice.</item>
/// </list>
/// The plan is read as the actual execution plan (<c>SET STATISTICS XML</c>) and the reads from <c>SET STATISTICS IO</c>, both of which work on SQL Server and on Azure SQL Edge. The cloud-side limit (30 receipts a minute) is the reason for the pacing.
/// </summary>
[Trait("Category", "Performance")]
public sealed class FiscalPerformanceTests(FiscalPerformanceTests.VolumeFixture volume, ITestOutputHelper output) : IClassFixture<FiscalPerformanceTests.VolumeFixture>
{
    private const int Days = 365;
    private const int PerDay = 150;
    private const int Total = Days * PerDay;

    /// <summary>The last receipts of the queue that are still pending (the head of the queue is number <c>Total - PendingTail + 1</c>).</summary>
    private const int PendingTail = 8;

    /// <summary>The transactions right before the newest ones that have a fiscal receipt but no print at all (counted as "not printed").</summary>
    private const int NotPrinted = 10;

    /// <summary>The newest receipts that wait in the print queue.</summary>
    private const int QueuedPrints = 10;

    private static readonly Regex Reads = new(@"Table '(?<table>[^']+)'\. Scan count (?<scans>\d+), logical reads (?<reads>\d+)", RegexOptions.Compiled);

    /// <summary>A year of sales on one register (365 days x 150), inserted with set-based SQL once for the class.</summary>
    public sealed class VolumeFixture : IAsyncLifetime
    {
        public KilianFactory Factory { get; private set; } = null!;

        public FiscalTestData.FiscalRegister Register { get; private set; } = null!;

        public TimeSpan SeedTime { get; private set; }

        public async Task InitializeAsync()
        {
            Factory = FiscalApi.NewE2EFactory(autoPrint: false, extra: FiscalApi.ManualWorker);
            var registerId = await FiscalTestData.SeedRegisterAsync(Factory, $"Kasse {Guid.NewGuid():N}");
            Register = await FiscalTestData.FiscalizeAsync(Factory, registerId);
            var today = Factory.Services.GetRequiredService<ShopClock>().Today(Factory.Time.GetUtcNow());

            var stopwatch = Stopwatch.StartNew();
            await using var connection = new SqlConnection(Factory.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 600;
            command.CommandText = SeedSql;
            command.Parameters.AddWithValue("@reg", Register.RegisterId);
            command.Parameters.AddWithValue("@queue", Register.QueueId);
            command.Parameters.AddWithValue("@profile", Register.ProfileVersionId);
            command.Parameters.AddWithValue("@printer", Register.ReceiptPrinterId);
            command.Parameters.AddWithValue("@today", today.ToDateTime(TimeOnly.MinValue));
            command.Parameters.AddWithValue("@now", Factory.Time.GetUtcNow());
            command.Parameters.AddWithValue("@by", Guid.NewGuid());
            command.Parameters.AddWithValue("@total", Total);
            command.Parameters.AddWithValue("@days", Days);
            command.Parameters.AddWithValue("@perDay", PerDay);
            command.Parameters.AddWithValue("@pendingTail", PendingTail);
            command.Parameters.AddWithValue("@notPrinted", NotPrinted);
            command.Parameters.AddWithValue("@queuedPrints", QueuedPrints);
            await command.ExecuteNonQueryAsync();
            SeedTime = stopwatch.Elapsed;
        }

        public Task DisposeAsync()
        {
            Factory.Dispose();
            return Task.CompletedTask;
        }
    }

    private const string SeedSql = """
        SET NOCOUNT ON;
        CREATE TABLE #nums (n int NOT NULL PRIMARY KEY);
        INSERT INTO #nums (n)
        SELECT TOP (@total) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) FROM sys.all_objects a CROSS JOIN sys.all_objects b CROSS JOIN sys.all_objects c;

        INSERT INTO RegisterDays (Id, RegisterId, [Date], OpenedAt, OpeningBalance, Status)
        SELECT NEWID(), @reg, DATEADD(day, -(d.n - 1), @today), @now, 0, CASE WHEN d.n = 1 THEN 1 ELSE 2 END
        FROM #nums d WHERE d.n <= @days;

        -- Number n belongs to day (n - 1) / @perDay, counted from the oldest day; the last day is today.
        INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, Subtotal, Total, PaymentMethod, Given, [Change], TurnoverAfter)
        SELECT NEWID(), @reg, t.n, 1, d.Id,
               DATEADD(second, ((t.n - 1) % @perDay) * 60, CAST(d.[Date] AS datetimeoffset)),
               @by, N'Test', 9.90, 9.90, 9.90, 9.90, 1, 10.00, 0.10, 9.90
        FROM #nums t
        JOIN RegisterDays d ON d.RegisterId = @reg AND d.[Date] = DATEADD(day, -(@days - 1) + (t.n - 1) / @perDay, @today);

        -- The tail is pending in the register's queue; every 50th older receipt is pending in one of 20 other queues (the filtered index holds them too).
        INSERT INTO FiscalReceipts (TransactionId, RegisterId, QueueId, Number, ReceiptCase, RegisterName, CompanyProfileVersionId, Status, ReceiptIdentification, CashBoxIdentification, QrData, State, SignedAt, ResponseMoment)
        SELECT t.Id, @reg,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 <> 0 THEN @queue ELSE CONVERT(uniqueidentifier, HASHBYTES('MD5', CAST(t.Number % 20 AS varchar(10)))) END,
               t.Number, 4707387510509010945, N'Kasse', @profile,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN 0 ELSE 1 END,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN NULL ELSE 'ft' + CONVERT(varchar(20), t.Number) END,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN NULL ELSE 'KILIAN-TEST-1' END,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN NULL ELSE '_R1-AT1_KILIAN-TEST-1_ft' + CONVERT(varchar(20), t.Number) + '_2026-01-01T00:00:00_0,00_0,00_0,00_0,00_0,00_AAAAAAAAAAA=_4B494C54455354_AAAAAAAA_c2lnbmF0dXJl' END,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN NULL ELSE 4707387510509010944 END,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN NULL ELSE t.RecordedAt END,
               CASE WHEN t.Number > @total - @pendingTail OR t.Number % 50 = 0 THEN NULL ELSE t.RecordedAt END
        FROM RegisterTransactions t WHERE t.RegisterId = @reg;

        INSERT INTO FiscalRequests (OperationId, TransactionId, Mode, Body, BodyHash, CreatedAt, HandedOutAt, HttpStatus, ResponseBody, CompletedAt)
        SELECT t.Id, t.Id, 1,
               N'{"ftQueueID":"' + CONVERT(nvarchar(36), f.QueueId) + N'","cbTerminalID":"Kasse","cbReceiptReference":"' + CONVERT(nvarchar(36), t.Id) + N'","cbReceiptMoment":"2026-01-01T00:00:00Z","cbChargeItems":[{"Quantity":1,"Description":"Artikel","Amount":9.90,"VATRate":20,"ftChargeItemCase":4707387510509010945}],"cbPayItems":[{"Quantity":1,"Description":"Bar","Amount":9.90,"ftPayItemCase":4707387510509010945}],"ftReceiptCase":4707387510509010945}',
               HASHBYTES('SHA2_256', CONVERT(varchar(36), t.Id)), t.RecordedAt,
               CASE WHEN f.Status = 0 THEN NULL ELSE t.RecordedAt END,
               CASE WHEN f.Status = 0 THEN NULL ELSE 201 END,
               CASE WHEN f.Status = 0 THEN NULL ELSE N'{"ftState":4707387510509010944}' END,
               CASE WHEN f.Status = 0 THEN NULL ELSE t.RecordedAt END
        FROM RegisterTransactions t JOIN FiscalReceipts f ON f.TransactionId = t.Id WHERE t.RegisterId = @reg;

        -- Prints: an original for every receipt, except the @notPrinted before the newest @queuedPrints (none) and the newest @queuedPrints (waiting in the print queue).
        INSERT INTO ReceiptPrints (Id, TransactionId, Variant, PrinterId, PrinterName, Automatic, Outcome, RequestedAt, RequestedById, RequestedByName)
        SELECT NEWID(), t.Id, 1, @printer, N'Bondrucker', 1,
               CASE WHEN t.Number > @total - @queuedPrints THEN 4 ELSE 1 END,
               CASE WHEN t.Number > @total - @queuedPrints THEN @now ELSE NULL END,
               CASE WHEN t.Number > @total - @queuedPrints THEN @by ELSE NULL END,
               CASE WHEN t.Number > @total - @queuedPrints THEN N'Test' ELSE NULL END
        FROM RegisterTransactions t
        WHERE t.RegisterId = @reg AND NOT (t.Number > @total - @queuedPrints - @notPrinted AND t.Number <= @total - @queuedPrints);

        UPDATE RegisterFiscalStates SET PendingCount = @pendingTail WHERE RegisterId = @reg;
        UPDATE RegisterStates SET OpenDayId = (SELECT Id FROM RegisterDays WHERE RegisterId = @reg AND [Date] = @today) WHERE RegisterId = @reg;
        DROP TABLE #nums;
        """;

    // ------------------------------------------------------------------ plan and reads

    private sealed record Inspection(IReadOnlyDictionary<string, int> LogicalReads, IReadOnlyList<(string PhysicalOp, string? Index, long ActualRowsRead)> Operators, TimeSpan Elapsed);

    /// <summary>Runs <paramref name="sql"/> with the actual plan and the I/O statistics switched on and returns what the optimizer did.</summary>
    private static async Task<Inspection> InspectAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        var reads = new Dictionary<string, int>();
        connection.InfoMessage += (_, e) =>
        {
            foreach (Match match in Reads.Matches(e.Message))
            {
                var table = match.Groups["table"].Value;
                reads[table] = reads.GetValueOrDefault(table) + int.Parse(match.Groups["reads"].Value);
            }
        };
        await connection.OpenAsync();
        await using (var setup = connection.CreateCommand())
        {
            setup.CommandText = "SET STATISTICS IO ON; SET STATISTICS XML ON;";
            await setup.ExecuteNonQueryAsync();
        }

        XDocument? plan = null;
        var stopwatch = Stopwatch.StartNew();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync();
            do
            {
                while (await reader.ReadAsync())
                {
                    if (reader.FieldCount == 1 && reader.GetName(0).Contains("Showplan", StringComparison.OrdinalIgnoreCase))
                    {
                        plan = XDocument.Parse(reader.GetString(0));
                    }
                }
            }
            while (await reader.NextResultAsync());
        }

        stopwatch.Stop();
        Assert.NotNull(plan);
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        var operators = plan!.Descendants(ns + "RelOp").Select(op =>
        {
            var index = op.Elements().Where(e => e.Name != ns + "RelOp").Select(e => e.Element(ns + "Object")).FirstOrDefault(o => o?.Attribute("Index") is not null)?.Attribute("Index")?.Value;
            var rowsRead = op.Elements(ns + "RunTimeInformation").Descendants(ns + "RunTimeCountersPerThread")
                .Sum(c => long.TryParse((string?)c.Attribute("ActualRowsRead") ?? (string?)c.Attribute("ActualRows"), out var value) ? value : 0);
            return (PhysicalOp: (string)op.Attribute("PhysicalOp")!, Index: index?.Trim('[', ']'), ActualRowsRead: rowsRead);
        }).ToList();
        return new Inspection(reads, operators, stopwatch.Elapsed);
    }

    private void Describe(string name, Inspection inspection) =>
        output.WriteLine($"{name}: {inspection.Elapsed.TotalMilliseconds:0.0} ms, logical reads {string.Join(", ", inspection.LogicalReads.Select(p => $"{p.Key}={p.Value}"))}, plan {string.Join(" > ", inspection.Operators.Select(o => $"{o.PhysicalOp}({o.Index}, rows {o.ActualRowsRead})"))}");

    [Fact]
    public async Task TheNextReceiptOfAQueue_IsOneSeekOnThePendingIndex_WithAYearOfSalesInTheTable()
    {
        output.WriteLine($"Seeded {Total} sales with receipts, requests and prints in {volume.SeedTime.TotalSeconds:0.0} s.");
        Assert.Equal(Total, await PosTestData.ScalarAsync<int>(volume.Factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", volume.Register.RegisterId)));
        var pending = await PosTestData.ScalarAsync<int>(volume.Factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE Status = 0");
        output.WriteLine($"Pending rows in the filtered index (all queues): {pending}");

        // The query of FiscalRequestService.NextAsync (the pick of the head receipt of the queue).
        string sql;
        await using (var scope = volume.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            var queueId = volume.Register.QueueId;
            sql = db.FiscalReceipts.AsNoTracking()
                .Where(r => r.QueueId == queueId && r.Status == FiscalReceiptStatus.Pending)
                .OrderBy(r => r.Number)
                .Select(r => new { r.TransactionId, r.Number, r.OutageReceiptAt })
                .Take(1)
                .ToQueryString();
        }

        var inspection = await InspectAsync(volume.Factory.ConnectionString, sql);
        Describe("next pick", inspection);

        var seeks = inspection.Operators.Where(o => o.Index == "IX_FiscalReceipts_Pending").ToList();
        Assert.Single(seeks);
        Assert.Equal("Index Seek", seeks[0].PhysicalOp);
        Assert.DoesNotContain(inspection.Operators, o => o.PhysicalOp.Contains("Scan", StringComparison.Ordinal));
        Assert.DoesNotContain(inspection.Operators, o => o.PhysicalOp.Contains("Sort", StringComparison.Ordinal));
        Assert.True(seeks[0].ActualRowsRead <= 1, $"The seek read {seeks[0].ActualRowsRead} rows for one pick.");
        Assert.True(inspection.LogicalReads.GetValueOrDefault("FiscalReceipts") <= 12, "The pick read more than 12 pages of FiscalReceipts.");

        // The whole step (the call the worker makes): the head is the first pending receipt of the tail.
        await using var scope2 = volume.Factory.Services.CreateAsyncScope();
        var stopwatch = Stopwatch.StartNew();
        var head = await scope2.ServiceProvider.GetRequiredService<FiscalRequestService>().NextAsync(volume.Register.QueueId, CancellationToken.None);
        stopwatch.Stop();
        output.WriteLine($"NextAsync (pick, resolve, claim, count behind): {stopwatch.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.NotNull(head.Document);
        Assert.Equal(PendingTail - 1, head.Document!.PendingAfter);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task TheFiscalTabAndTheRegisterRead_AnswerInUnderOneSecond_WithAYearOfSales()
    {
        using var client = volume.Factory.CreateClientAs(Caller.Admin);
        var urls = new[] { $"/api/registers/{volume.Register.RegisterId}/fiscal", $"/api/registers/{volume.Register.RegisterId}", "/api/registers" };
        foreach (var url in urls)
        {
            // The first call warms up the plans and the connection pool; the next five are measured.
            using (var warm = await client.GetAsync(url))
            {
                Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            }

            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                var stopwatch = Stopwatch.StartNew();
                using var response = await client.GetAsync(url);
                stopwatch.Stop();
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                times.Add(stopwatch.Elapsed.TotalMilliseconds);
            }

            output.WriteLine($"GET {url.Replace(volume.Register.RegisterId.ToString(), "{id}", StringComparison.Ordinal)}: median {times.OrderBy(t => t).ElementAt(2):0.0} ms, max {times.Max():0.0} ms");
            Assert.True(times.Max() < 1000, $"GET {url} took {times.Max():0} ms.");
        }

        // The summary counts what the seed set up: the sales of today without a printed original and without a print on its way.
        using var tile = await client.GetAsync($"/api/registers/{volume.Register.RegisterId}");
        using var json = System.Text.Json.JsonDocument.Parse(await tile.Content.ReadAsStringAsync());
        Assert.Equal(NotPrinted, json.RootElement.GetProperty("fiscal").GetProperty("receiptsNotPrinted").GetInt32());
    }

    [Fact]
    public async Task ThePollForQueuedReceiptPrints_ReadsOnlyThePartialIndex_WithAYearOfPrints()
    {
        Assert.Equal(Total - NotPrinted, await PosTestData.ScalarAsync<int>(volume.Factory, "SELECT COUNT(*) FROM ReceiptPrints"));

        // The query of ReceiptPrintService.QueuedAsync (the recovery poll of the automatic printer, batch of 50).
        string sql;
        await using (var scope = volume.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            sql = db.ReceiptPrints.AsNoTracking().Where(p => p.Outcome == Kilian.Api.Receipts.ReceiptPrintOutcome.Queued)
                .OrderBy(p => p.RequestedAt).Select(p => p.Id).Take(50).ToQueryString();
        }

        var inspection = await InspectAsync(volume.Factory.ConnectionString, sql);
        Describe("queued print poll", inspection);

        var access = inspection.Operators.Where(o => o.PhysicalOp.Contains("Index", StringComparison.Ordinal) || o.PhysicalOp.Contains("Scan", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(access);
        Assert.All(access, o => Assert.Equal("IX_ReceiptPrints_Queued", o.Index));
        Assert.DoesNotContain(inspection.Operators, o => o.PhysicalOp is "Clustered Index Scan" or "Table Scan");
        Assert.DoesNotContain(inspection.Operators, o => o.PhysicalOp.Contains("Sort", StringComparison.Ordinal));
        Assert.True(access.Sum(o => o.ActualRowsRead) <= QueuedPrints, "The poll read rows that are not queued.");
        Assert.True(inspection.LogicalReads.GetValueOrDefault("ReceiptPrints") <= 5, "The poll read more than 5 pages of ReceiptPrints.");
    }

    // ------------------------------------------------------------------ catch-up and replicas

    private static async Task<List<Guid>> SellAsync(KilianFactory factory, Guid registerId, Guid articleId, int count)
    {
        var sales = new List<Guid>();
        using var client = factory.CreateClientAs(Caller.User);
        for (var i = 0; i < count; i++)
        {
            var id = Guid.CreateVersion7();
            using var response = await SaleApi.RecordAsync(client, registerId, SaleApi.Sale(id, SaleApi.Line(articleId, 1, 9.90m)));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            sales.Add(id);
        }

        return sales;
    }

    /// <summary>
    /// The catch-up after an outage: 100 pending receipts, 300 ms per sign call, the production pacing of 2,2 s. Production takes about 4 minutes for it (99 pauses of 2,2 s plus 100 x 0,3 s of cloud
    /// time, 248 s), which is far under the 30 receipts a minute of the cloud and under SC-003's 10 minutes. The test runs on the host's virtual clock: the latency of the fake and the pacing are
    /// both waited on it, and a driver moves it forward, so that the real duration is only the database work.
    /// </summary>
    [Fact]
    public async Task ACatchUpOf100Receipts_KeepsTheOrder_AndTheProductionPacing()
    {
        using var factory = FiscalApi.NewE2EFactory(autoPrint: false, extra: FiscalApi.ManualWorker);
        var api = new FiscalApi(factory);
        var register = await SaleApi.SeedRegisterAsync(factory);
        var queue = await PosTestData.ScalarAsync<Guid>(factory, "SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
        var article = await SaleApi.SeedArticleAsync(factory, 20m);
        var sales = await SellAsync(factory, register.RegisterId, article, 100);

        var latency = TimeSpan.FromMilliseconds(300);
        var pacing = TimeSpan.FromSeconds(2.2);
        factory.Services.GetRequiredService<IOptions<FiscalSigningOptions>>().Value.Pacing = pacing;
        api.Cloud.BeforeAnswer = (_, ct) => Task.Delay(latency, factory.Time, ct);

        var started = factory.Time.GetUtcNow();
        var real = Stopwatch.StartNew();
        var pass = api.Worker.RunPassAsync(CancellationToken.None);
        while (!pass.IsCompleted)
        {
            // 100 ms of virtual time for 5 ms of real time: the waits of the worker (latency, pacing) pass without the test taking minutes.
            factory.Time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.WhenAny(pass, Task.Delay(5));
        }

        Assert.False(await pass);
        real.Stop();
        var virtualSpan = factory.Time.GetUtcNow() - started;

        var calls = api.Cloud.Calls.Where(c => c.Path == "sign").ToList();
        Assert.Equal(sales, calls.Select(c => c.OperationId).ToList());
        Assert.Equal(1, api.Cloud.MaxInFlight(queue));
        for (var i = 1; i < calls.Count; i++)
        {
            // The call of one receipt starts at least the pacing after the answer of the one before it (which took the latency).
            Assert.True(calls[i].At - calls[i - 1].At >= pacing + latency, $"Calls {i - 1} and {i} are only {(calls[i].At - calls[i - 1].At).TotalSeconds:0.00} s apart.");
        }

        var span = calls[^1].At - calls[0].At;
        Assert.True(span >= 99 * (pacing + latency), "The catch-up was faster than the pacing allows.");
        Assert.Equal(0, await PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 0", ("@r", register.RegisterId)));
        Assert.Equal(100, await PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 1", ("@r", register.RegisterId)));
        output.WriteLine($"Catch-up of 100 receipts: first to last call {span.TotalSeconds:0.0} s (virtual), total {virtualSpan.TotalSeconds:0.0} s (virtual, with the driver's steps), real {real.Elapsed.TotalSeconds:0.0} s; minimum by pacing {99 * (pacing + latency).TotalSeconds:0.0} s.");
    }

    [Fact]
    public async Task TwoReplicas_NeverSignOneQueueAtTheSameTime_AndNeverSignAnOperationTwice()
    {
        using var factory = FiscalApi.NewE2EFactory(autoPrint: false, extra: FiscalApi.ManualWorker);
        var api = new FiscalApi(factory);
        var article = await SaleApi.SeedArticleAsync(factory, 20m);
        var registers = new List<(Guid RegisterId, Guid QueueId, List<Guid> Sales)>();
        for (var i = 0; i < 3; i++)
        {
            var register = await SaleApi.SeedRegisterAsync(factory);
            var queue = await PosTestData.ScalarAsync<Guid>(factory, "SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
            registers.Add((register.RegisterId, queue, await SellAsync(factory, register.RegisterId, article, 20)));
        }

        // The second replica: another worker over the same database and the same cloud (the lease in the database is the only thing that keeps them apart).
        var first = api.Worker;
        var second = ActivatorUtilities.CreateInstance<FiscalSigningWorker>(factory.Services);
        Assert.NotSame(first, second);
        api.Cloud.BeforeAnswer = (_, ct) => Task.Delay(15, ct);

        var passes = 0;
        var real = Stopwatch.StartNew();
        while (await PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE Status = 0") > 0)
        {
            Assert.True(real.Elapsed < TimeSpan.FromSeconds(60), "The replicas did not finish in time.");
            await Task.WhenAll(first.RunPassAsync(CancellationToken.None), second.RunPassAsync(CancellationToken.None));
            passes++;
        }

        var signed = api.Cloud.SignOperations;
        Assert.Equal(signed.Count, signed.Distinct().Count());
        Assert.Equal(60, signed.Count);
        foreach (var (_, queue, sales) in registers)
        {
            Assert.Equal(1, api.Cloud.MaxInFlight(queue));
            var ofQueue = api.Cloud.Calls.Where(c => c.Path == "sign" && c.Queue == queue.ToString("D")).Select(c => c.OperationId).ToList();
            Assert.Equal(sales, ofQueue);
        }

        output.WriteLine($"Two replicas, 3 queues x 20 receipts: {passes} passes, {real.Elapsed.TotalSeconds:0.0} s real, max in flight per queue 1, {signed.Count} distinct operations.");
    }
}
