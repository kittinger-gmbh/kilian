using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.CardTerminals;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Shared helpers of the card payment tests of the register (feature 013, US1): a host with test auth (fake SumUp client, no sweeper loop), a
/// register with an assigned online terminal and an article, the request of <c>POST /api/pos/registers/{id}/card-payment</c> and the reads.
/// </summary>
internal sealed class CardPaymentApi
{
    private static int _name;

    private readonly KilianFactory _factory;

    public CardPaymentApi(KilianFactory factory)
    {
        _factory = factory;
        Terminals = new CardTerminalApi(factory);
    }

    /// <summary>A register with its terminal (the fake reader id) and an article to sell.</summary>
    public sealed record Setup(Guid RegisterId, Guid LocationId, Guid TerminalId, string ReaderId, Guid ArticleId);

    public CardTerminalApi Terminals { get; }

    public KilianFactory Factory => _factory;

    public FakeSumUpClient Fake => Terminals.Fake;

    public FakeTimeProviderAccess Clock => new(_factory);

    public static string Url(Guid registerId) => $"/api/pos/registers/{registerId}/card-payment";

    /// <summary>A host with test auth, the fake SumUp client and a capturing log provider (read it with <see cref="Logs"/>).</summary>
    public static KilianFactory NewFactory()
    {
        var factory = CardTerminalApi.NewFactory();
        factory.LogProvider = new CapturingLoggerProvider();
        return factory;
    }

    public IEnumerable<CapturedLog> Logs => ((CapturingLoggerProvider)_factory.LogProvider!).Entries;

    /// <summary>An active register on a new location with an online terminal assigned, and an article (20 % tax).</summary>
    public async Task<Setup> SeedAsync(bool assignTerminal = true)
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        var terminal = await Terminals.SeedTerminal("Solo " + Interlocked.Increment(ref _name) + " " + Guid.NewGuid().ToString("N")[..8]);
        if (assignTerminal)
        {
            await Terminals.Assign(register.RegisterId, terminal.Id);
        }

        return new Setup(register.RegisterId, register.LocationId, terminal.Id, terminal.ReaderId, article);
    }

    /// <summary>A second register that shares the terminal of <paramref name="first"/>.</summary>
    public async Task<Setup> SeedSharingAsync(Setup first)
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        await Terminals.Assign(register.RegisterId, first.TerminalId);
        return first with { RegisterId = register.RegisterId, LocationId = register.LocationId };
    }

    /// <summary>The start request: one line of the article at <paramref name="price"/>, the cash part and the amount handed over.</summary>
    public static JsonObject StartBody(Guid saleId, Guid article, decimal price, decimal cashPart = 0m, decimal? given = null, decimal count = 1m)
    {
        var body = new JsonObject
        {
            ["sale"] = new JsonObject
            {
                ["id"] = saleId.ToString(),
                ["lines"] = new JsonArray(SaleApi.Line(article, count, price)),
            },
            ["cashPart"] = JsonValue.Create(cashPart),
        };
        if (given is { } handedOver)
        {
            body["given"] = JsonValue.Create(handedOver);
        }

        return body;
    }

    public async Task<HttpResponseMessage> StartAsync(Guid registerId, JsonNode body, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync(Url(registerId), SaleApi.Content(body));
    }

    /// <summary>Starts a payment of one article at <paramref name="price"/> and expects 201.</summary>
    public async Task<JsonElement> StartOkAsync(Setup setup, decimal price, Guid? saleId = null, decimal cashPart = 0m)
    {
        using var response = await StartAsync(setup.RegisterId, StartBody(saleId ?? Guid.CreateVersion7(), setup.ArticleId, price, cashPart));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync(response);
    }

    public async Task<HttpResponseMessage> GetAsync(Guid registerId, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.GetAsync(Url(registerId));
    }

    /// <summary><c>DELETE …/card-payment</c> ("Zahlung abbrechen") with the given <c>If-Match</c> (none when <c>null</c>).</summary>
    public async Task<HttpResponseMessage> AbortAsync(Guid registerId, string? etag, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        using var request = new HttpRequestMessage(HttpMethod.Delete, Url(registerId));
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        return await client.SendAsync(request);
    }

    /// <summary><c>POST …/card-payments/{id}/resolve</c> with the given <c>If-Match</c> (none when <c>null</c>).</summary>
    public async Task<HttpResponseMessage> ResolveAsync(Guid registerId, Guid paymentId, string? etag, Caller caller = Caller.Admin)
    {
        using var client = _factory.CreateClientAs(caller);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/pos/registers/{registerId}/card-payments/{paymentId}/resolve");
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        return await client.SendAsync(request);
    }

    /// <summary>
    /// Brings a payment of 0,99 € (the fake keeps it pending) to <c>unclear</c> through the API: the reader goes offline (terminate fails,
    /// the checkout stays pending), 60 s pass (<c>timingOut</c>), 20 s more (<c>unclear</c>). Returns the payment id and the ETags seen on the way.
    /// </summary>
    public async Task<(Guid PaymentId, string TimingOutETag, string UnclearETag)> MakeUnclearAsync(Setup setup)
    {
        var started = await StartOkAsync(setup, 0.99m);
        Fake.UpdateReader(setup.ReaderId, "OFFLINE", null, null);
        Advance(TimeSpan.FromSeconds(60));
        var (timingOut, timingOutETag) = await PollAsync(setup.RegisterId);
        Assert.Equal("timingOut", timingOut.GetProperty("status").GetString());
        Advance(TimeSpan.FromSeconds(20));
        var (unclear, unclearETag) = await PollAsync(setup.RegisterId);
        Assert.Equal("unclear", unclear.GetProperty("status").GetString());
        return (started.GetProperty("id").GetGuid(), timingOutETag!, unclearETag!);
    }

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    /// <summary>Polls the register's payment once and returns the body (expects 200).</summary>
    public async Task<(JsonElement Body, string? ETag)> PollAsync(Guid registerId)
    {
        using var response = await GetAsync(registerId);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return (await ReadAsync(response), response.Headers.ETag?.ToString());
    }

    /// <summary><c>GET /api/pos/registers/{id}/card-terminal</c>: the register's terminal with its effective status (expects 200).</summary>
    public async Task<JsonElement> GetTerminalAsync(Guid registerId, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        using var response = await client.GetAsync($"/api/pos/registers/{registerId}/card-terminal");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    public static string Code(JsonElement problem) => problem.GetProperty("code").GetString()!;

    /// <summary>The calls of the fake to one reader, of one kind.</summary>
    public int CallCount(string readerId, Kilian.Api.SumUp.SumUpOperation operation) =>
        Fake.Calls.Count(c => c.ReaderId == readerId && c.Operation == operation);

    public Task<T> Scalar<T>(string sql, params (string Name, object Value)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    public Task<int> PaymentRows(Guid registerId) =>
        Scalar<int>("SELECT COUNT(*) FROM CardPayments WHERE RegisterId = @r", ("@r", registerId));

    public Task<int> TransactionRows(Guid registerId) => PosTestData.CountTransactionsAsync(_factory, registerId);

    /// <summary>The status number of the register's only payment (SQL): 1 starting, 2 running, 5 succeeded, 6 failed, ...</summary>
    public Task<byte> StatusOf(Guid registerId) =>
        Scalar<byte>("SELECT TOP 1 [Status] FROM CardPayments WHERE RegisterId = @r ORDER BY StartedAt DESC", ("@r", registerId));

    /// <summary>The scheduled sweeper of the host; run one step with <see cref="Kilian.Api.Pos.CardPaymentSweeper.RunOnceAsync"/>.</summary>
    public Kilian.Api.Pos.CardPaymentSweeper Sweeper => _factory.Services.GetRequiredService<Kilian.Api.Pos.CardPaymentSweeper>();

    /// <summary>
    /// Inserts a card payment of the register directly (SQL, through EF), for states the API does not reach quickly: a stale <c>starting</c> row, an
    /// <c>unclear</c> payment. The day is the register's open day, or one that is created.
    /// </summary>
    public async Task<Guid> InsertPaymentAsync(Setup setup, Kilian.Api.Pos.CardPaymentStatus status, DateTimeOffset startedAt, string? checkoutId = null, decimal total = 10.00m)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Kilian.Api.Data.KilianDbContext>();
        var dayId = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(
                db.RegisterStates.Where(r => r.RegisterId == setup.RegisterId).Select(r => r.OpenDayId))
            ?? await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                db.RegisterDays.Where(d => d.RegisterId == setup.RegisterId).OrderByDescending(d => d.Date).Select(d => (Guid?)d.Id))
            ?? await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory));
        var payment = new Kilian.Api.Pos.CardPayment
        {
            RegisterId = setup.RegisterId,
            TerminalId = setup.TerminalId,
            TerminalName = "Solo",
            SaleId = Guid.CreateVersion7(),
            DayId = dayId,
            SaleRequest = "{}",
            Total = total,
            CashPart = 0m,
            Amount = total,
            Status = status,
            CheckoutId = checkoutId,
            ClientTransactionId = checkoutId is null ? null : "ctid_" + checkoutId,
            StartedAt = startedAt,
            Deadline = startedAt + TimeSpan.FromSeconds(60),
            StartedById = Guid.NewGuid(),
            StartedByName = "Test",
        };
        db.CardPayments.Add(payment);
        await db.SaveChangesAsync();
        return payment.Id;
    }

    /// <summary>Moves the host's fake clock.</summary>
    public void Advance(TimeSpan by) => _factory.Time.Advance(by);
}

/// <summary>Reads the host's fake clock.</summary>
internal readonly struct FakeTimeProviderAccess(KilianFactory factory)
{
    public DateTimeOffset Now => factory.Time.GetUtcNow();
}
