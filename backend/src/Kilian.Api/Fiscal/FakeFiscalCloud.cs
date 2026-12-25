using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Fiscal;

/// <summary>What the fake cloud cashbox does with a call (<c>PUT /api/test/fiscal-cloud</c>).</summary>
public enum FakeFiscalCloudMode
{
    /// <summary>Signs: the answer carries a QR item and the regular <c>ftState</c>.</summary>
    Ok,

    /// <summary>The cloud answers, but the signature device failed: <c>ftState</c> has the <c>0x02</c> bit, the QR item the failure caption.</summary>
    DeviceFailed,

    /// <summary>No answer at all (a network error).</summary>
    Unreachable,

    /// <summary>The cloud answers 401: the cashbox id or the access token is rejected.</summary>
    CredentialsRejected,

    /// <summary>The cloud answers 429 (burst limit), with <see cref="FakeFiscalCloud.RetryAfter"/> when set. Tests only.</summary>
    RateLimited,
}

/// <summary>One call the fake cloud received (the body is kept for tests; it holds no secret).</summary>
public sealed record FakeFiscalCloudCall(string Path, Guid OperationId, string Queue, string Body, DateTimeOffset At);

/// <summary>
/// The fake fiskaltrust cloud cashbox for the E2E host and the integration tests (feature 012, T121, T137; research R18, R26): an <see cref="HttpMessageHandler"/> that is the primary handler of
/// <see cref="FiscalCloudClient"/> where the fence of research R15 is open. It checks the four headers like the real cloud (a wrong id or token is a 401), answers
/// <c>/echo</c>, <c>/sign</c> and <c>/journal</c> with deterministic, fiskaltrust-like JSON (Kassen-ID <see cref="CashBoxIdentification"/>, <c>ftReceiptIdentification</c>
/// <c>ft{hex counter}#{counter}</c> counted per queue, a QR item in RKSV syntax with a fake but deterministic signature chain), stores every answer by <c>x-operation-id</c> and replays it with 200
/// (a repeat with another body is a 409), finds an original by its <c>cbReceiptReference</c> for the lookup flag <c>0x8000</c> (400 with a problem body without <c>ftState</c> otherwise, as recorded in spike S1), and sets the late bit
/// <c>0x08</c> of a late-signed receipt. Everything is switched in code by <see cref="Mode"/>. Safe for concurrent use.
/// </summary>
public sealed class FakeFiscalCloud : HttpMessageHandler
{
    /// <summary>The Kassen-ID (<c>ftCashBoxIdentification</c>) of every answer.</summary>
    public const string CashBoxIdentification = "KILIAN-TEST-1";

    /// <summary>The cashbox id the fake accepts (<c>x-cashbox-id</c>).</summary>
    public const string CashBoxId = "00000000-0000-0000-0000-00000000cb01";

    /// <summary>The access token the fake accepts. It must never show up in a log or a response.</summary>
    public const string AccessToken = "FAKE-ACCESS-TOKEN-NEVER-LOGGED";

    /// <summary>The fake AES key of the queue in the status journal (<c>EncryptionKeyBase64</c>, in clear as in spike S1). Tests scan for it: no table, response, log or export may hold it.</summary>
    public const string EncryptionKeyBase64 = "S0lMSUFOLUZBS0UtRU5DUllQVElPTi1LRVktTkVWRVItTE9HR0VE";

    /// <summary>The POS system id the fake accepts (<c>x-possystem-id</c>).</summary>
    public const string PosSystemId = "00000000-0000-0000-0000-0000000000f1";

    /// <summary>The base URL of the fake (the sandbox host, so that the options validation passes).</summary>
    public const string BaseUrl = "https://possystem-api-sandbox.fiskaltrust.eu/v2";

    /// <summary><c>ftState</c> of a working Austrian queue: <c>0x4154</c> (AT) with the 0x2000 country flags.</summary>
    public const long OkState = 0x4154200000000000;

    /// <summary>The bit of <c>ftState</c> that marks a failed signature device.</summary>
    public const long DeviceFailedBit = 0x02;

    /// <summary>The bit of <c>ftState</c> of a late-signed receipt (fixture <c>late-sale</c>).</summary>
    public const long LateBit = 0x08;

    /// <summary>The <c>ftState</c> of a lookup that found nothing (<c>0x4154_2000_EEEE_EEEE</c>).</summary>
    public const long ErrorState = 0x4154_2000_EEEE_EEEE;

    /// <summary>Caption and signature text of a receipt the signature device could not sign (RKSV § 17).</summary>
    public const string DeviceFailedCaption = "Sicherheitseinrichtung ausgefallen";

    private const long QrSignatureFormat = 0x03;
    private const long QrSignatureType = 0x4154000000000001;
    private const string CertificateSerial = "4B494C54455354";
    private const string FallbackMoment = "2026-01-01T00:00:00Z";
    private const long ReceiptRequestFlag = 0x8000L << 16;
    private const long LateFlag = 0x0001L << 16;

    private readonly object _lock = new();
    private readonly Dictionary<string, QueueState> _queues = [];
    private readonly Dictionary<Guid, Stored> _byOperation = [];
    private readonly Dictionary<(string Reference, long Case), string> _byReference = [];
    private readonly List<FakeFiscalCloudCall> _calls = [];
    private readonly Dictionary<string, int> _inFlight = [];
    private readonly Dictionary<string, int> _maxInFlight = [];
    private readonly TimeProvider _time;
    private FakeFiscalCloudMode _mode = FakeFiscalCloudMode.Ok;

    public FakeFiscalCloud(TimeProvider time)
    {
        _time = time;
    }

    private sealed class QueueState
    {
        public int Counter;
        public string? LastSignature;
        public readonly List<string> Compact = [];
    }

    private sealed record Stored(string RequestBody, string ResponseBody);

    /// <summary>How the fake answers. Default <see cref="FakeFiscalCloudMode.Ok"/>.</summary>
    public FakeFiscalCloudMode Mode
    {
        get
        {
            lock (_lock)
            {
                return _mode;
            }
        }
        set
        {
            lock (_lock)
            {
                _mode = value;
            }
        }
    }

    /// <summary>The <c>Retry-After</c> of a 429 answer (<see cref="FakeFiscalCloudMode.RateLimited"/>); <c>null</c> sends none.</summary>
    public TimeSpan? RetryAfter { get; set; }

    /// <summary>A hook that runs before the answer of a sign call (while it is in flight) and of an echo or journal call (tests hold a call here to look at the database, or to count concurrent calls).</summary>
    public Func<FakeFiscalCloudCall, CancellationToken, Task>? BeforeAnswer { get; set; }

    /// <summary>Replaces the answer of an echo or journal call (status and body), for the queue check; <c>null</c> keeps the default answer.</summary>
    public Func<FakeFiscalCloudCall, (HttpStatusCode Status, string Body)?>? Override { get; set; }

    /// <summary>The calls received so far, in order.</summary>
    public IReadOnlyList<FakeFiscalCloudCall> Calls
    {
        get
        {
            lock (_lock)
            {
                return _calls.ToArray();
            }
        }
    }

    /// <summary>The operation ids of the sign calls received so far, in order.</summary>
    public IReadOnlyList<Guid> SignOperations => Calls.Where(c => c.Path == "sign").Select(c => c.OperationId).ToArray();

    /// <summary>The most sign calls of the queue that were in flight at the same time.</summary>
    public int MaxInFlight(Guid queueId)
    {
        lock (_lock)
        {
            return _maxInFlight.GetValueOrDefault(queueId.ToString("D"));
        }
    }

    /// <summary>Forgets the calls, the stored answers and the counters (a fresh cloud).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _queues.Clear();
            _byOperation.Clear();
            _byReference.Clear();
            _calls.Clear();
            _inFlight.Clear();
            _maxInFlight.Clear();
            _mode = FakeFiscalCloudMode.Ok;
            RetryAfter = null;
            BeforeAnswer = null;
            Override = null;
        }
    }

    /// <summary>Registers the fake as the primary handler of <see cref="FiscalCloudClient"/> and sets its options (the E2E fence of research R15; call it after <c>AddFiscal</c>).</summary>
    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<FakeFiscalCloud>();
        services.AddOptions<FiscalCloudOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            // A test that wants "not set up" passes Fiscal:Enabled=false.
            options.Enabled = !bool.TryParse(configuration[$"{FiscalCloudOptions.SectionName}:Enabled"], out var enabled) || enabled;
            options.BaseUrl = BaseUrl;
            options.PosSystemId = PosSystemId;
            options.CashBoxId = CashBoxId;
            options.AccessToken = AccessToken;
        });
        services.AddOptions<FiscalSigningOptions>().Configure(options => options.Pacing = TimeSpan.Zero);
        services.AddHttpClient<FiscalCloudClient>().ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<FakeFiscalCloud>());
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        // The singleton outlives the handler lifetime of the HttpClient factory: a disposed chain must not dispose it.
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath.TrimEnd('/').Split('/')[^1];
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var operationId = Guid.TryParse(request.Headers.TryGetValues("x-operation-id", out var ids) ? ids.FirstOrDefault() : null, out var parsed) ? parsed : Guid.Empty;
        var parsedRequest = ReadRequest(body);
        var call = new FakeFiscalCloudCall(path, operationId, parsedRequest.Queue, body, _time.GetUtcNow());

        FakeFiscalCloudMode mode;
        lock (_lock)
        {
            mode = _mode;
            _calls.Add(call);
        }

        if (mode == FakeFiscalCloudMode.Unreachable)
        {
            // The hook runs here too: a test holds the call while it is decided to fail, to switch the mode and retry before the failure reaches the worker.
            if (BeforeAnswer is { } hold)
            {
                await hold(call, cancellationToken);
            }

            throw new HttpRequestException("The fake cloud is unreachable.");
        }

        if (mode == FakeFiscalCloudMode.CredentialsRejected || !HeadersAccepted(request))
        {
            return Answer(HttpStatusCode.Unauthorized, """{"title":"Unauthorized"}""");
        }

        if (mode == FakeFiscalCloudMode.RateLimited)
        {
            var limited = Answer((HttpStatusCode)429, """{"title":"Too Many Requests"}""");
            if (RetryAfter is { } wait)
            {
                limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);
            }

            return limited;
        }

        switch (path)
        {
            case "echo":
                return await ProbeAnswerAsync(call, cancellationToken, () => Answer(HttpStatusCode.OK, body.Length > 0 ? body : """{"Message":"Hello fiskaltrust!"}"""));
            case "journal":
                return await ProbeAnswerAsync(call, cancellationToken, () => Answer(HttpStatusCode.OK, Journal()));
            case "sign":
                return await SignAsync(call, parsedRequest, mode == FakeFiscalCloudMode.DeviceFailed, body, cancellationToken);
            default:
                return Answer(HttpStatusCode.NotFound, """{"title":"Not Found"}""");
        }
    }

    private static bool HeadersAccepted(HttpRequestMessage request) =>
        Header(request, "x-cashbox-id") == CashBoxId
        && Header(request, "x-cashbox-accesstoken") == AccessToken
        && Header(request, "x-possystem-id") == PosSystemId;

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static HttpResponseMessage Answer(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>The answer of an echo or journal call: the hook first, then the override of this call or the default answer.</summary>
    private async Task<HttpResponseMessage> ProbeAnswerAsync(FakeFiscalCloudCall call, CancellationToken cancellationToken, Func<HttpResponseMessage> fallback)
    {
        if (BeforeAnswer is { } hook)
        {
            await hook(call, cancellationToken);
        }

        Func<FakeFiscalCloudCall, (HttpStatusCode Status, string Body)?>? replace;
        lock (_lock)
        {
            replace = Override;
        }

        return replace?.Invoke(call) is { } overridden ? Answer(overridden.Status, overridden.Body) : fallback();
    }

    private async Task<HttpResponseMessage> SignAsync(FakeFiscalCloudCall call, ParsedRequest request, bool failed, string body, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var now = _inFlight.GetValueOrDefault(request.Queue) + 1;
            _inFlight[request.Queue] = now;
            _maxInFlight[request.Queue] = Math.Max(_maxInFlight.GetValueOrDefault(request.Queue), now);
        }

        try
        {
            if (BeforeAnswer is { } hook)
            {
                await hook(call, cancellationToken);
            }

            lock (_lock)
            {
                return SignLocked(call, request, failed, body);
            }
        }
        finally
        {
            lock (_lock)
            {
                _inFlight[request.Queue]--;
            }
        }
    }

    private HttpResponseMessage SignLocked(FakeFiscalCloudCall call, ParsedRequest request, bool failed, string body)
    {
        // A repeat of an operation is answered with the stored response (200); another body for the same id is a conflict (409).
        if (call.OperationId != Guid.Empty && _byOperation.TryGetValue(call.OperationId, out var stored))
        {
            return stored.RequestBody == body
                ? Answer(HttpStatusCode.OK, stored.ResponseBody)
                : Answer(HttpStatusCode.Conflict, """{"title":"The operation id was used with another body."}""");
        }

        // A lookup (ReceiptRequest flag) finds the response of the original or says that no receipt exists.
        var baseCase = request.Case & ~ReceiptRequestFlag;
        if ((request.Case & ReceiptRequestFlag) != 0)
        {
            return _byReference.TryGetValue((request.Reference, baseCase), out var original)
                ? Answer(HttpStatusCode.OK, original)
                : Answer(HttpStatusCode.BadRequest, LookupNotFoundBody);
        }

        var late = (request.Case & LateFlag) != 0;
        if (!_queues.TryGetValue(request.Queue, out var queue))
        {
            queue = new QueueState();
            _queues[request.Queue] = queue;
        }

        queue.Counter++;
        var identification = $"ft{queue.Counter.ToString("X", CultureInfo.InvariantCulture)}#{queue.Counter.ToString(CultureInfo.InvariantCulture)}";
        var previous = (queue.LastSignature ?? Base64(SHA256.HashData(Encoding.UTF8.GetBytes(CashBoxIdentification))))[..8];
        var turnover = Base64(SHA256.HashData(Encoding.UTF8.GetBytes($"{request.Queue}|{queue.Counter}"))[..8]);
        var payload = string.Join(
            '_',
            "_R1-AT1",
            CashBoxIdentification,
            identification,
            request.Moment.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            Amount(request.Normal),
            Amount(request.Reduced1),
            Amount(request.Reduced2),
            Amount(request.Zero),
            Amount(request.Special),
            turnover,
            CertificateSerial,
            previous);
        var signature = failed
            ? Base64(Encoding.UTF8.GetBytes(DeviceFailedCaption))
            : Base64(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        var data = $"{payload}_{signature}";
        queue.LastSignature = signature;
        if (!failed)
        {
            queue.Compact.Add(data);
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("ftCashBoxID", CashBoxId);
            writer.WriteString("ftQueueID", request.Queue);
            writer.WriteString("ftCashBoxIdentification", CashBoxIdentification);
            writer.WriteString("ftReceiptIdentification", identification);
            writer.WriteString("ftReceiptMoment", request.MomentText);
            writer.WriteNumber("ftState", OkState | (failed ? DeviceFailedBit : 0) | (late ? LateBit : 0));
            writer.WriteStartArray("ftSignatures");
            writer.WriteStartObject();
            writer.WriteNumber("ftSignatureFormat", QrSignatureFormat);
            writer.WriteNumber("ftSignatureType", QrSignatureType);
            writer.WriteString("Caption", failed ? DeviceFailedCaption : "www.fiskaltrust.at");
            writer.WriteString("Data", data);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        var responseBody = Encoding.UTF8.GetString(stream.ToArray());
        if (call.OperationId != Guid.Empty)
        {
            _byOperation[call.OperationId] = new Stored(body, responseBody);
        }

        if (request.Reference.Length > 0)
        {
            _byReference[(request.Reference, request.Case)] = responseBody;
        }

        return Answer(HttpStatusCode.Created, responseBody);
    }

    /// <summary>What the cloud answers to a lookup of an unknown receipt (spike S1, fixture <c>lookup-not-found</c>): HTTP 400 and a problem body without <c>ftState</c>.</summary>
    private const string LookupNotFoundBody = """{"type":"https://tools.ietf.org/html/rfc9110","title":"Error","status":400,"detail":"\" Empty response from Middleware.\""}""";

    /// <summary>A small DEP-7-like journal: the Kassen-ID and the compact receipts signed so far (all queues, ordered by queue and number).</summary>
    private string Journal()
    {
        lock (_lock)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("ftCashBoxIdentification", CashBoxIdentification);
                writer.WriteString("Kassen-ID", CashBoxIdentification);
                writer.WriteStartArray("Belege-Gruppe");
                foreach (var (_, state) in _queues.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("Signaturzertifikat", CertificateSerial);
                    // The real status journal carries the queue's AES key in clear (spike S1): KILIAN must never store, log or return it.
                    writer.WriteString("EncryptionKeyBase64", EncryptionKeyBase64);
                    writer.WriteStartArray("Zertifizierungsstellen");
                    writer.WriteEndArray();
                    writer.WriteStartArray("Belege-kompakt");
                    foreach (var compact in state.Compact)
                    {
                        writer.WriteStringValue(compact);
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes);

    /// <summary>RKSV amounts: two decimals with a comma.</summary>
    private static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    private sealed record ParsedRequest(
        string Queue,
        string MomentText,
        DateTime Moment,
        decimal Normal,
        decimal Reduced1,
        decimal Reduced2,
        decimal Zero,
        decimal Special,
        string Reference,
        long Case);

    private static ParsedRequest ReadRequest(string body)
    {
        var queue = string.Empty;
        var reference = string.Empty;
        var receiptCase = 0L;
        var momentText = FallbackMoment;
        decimal normal = 0, reduced1 = 0, reduced2 = 0, zero = 0, special = 0;
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("ftQueueID", out var queueId) && queueId.ValueKind == JsonValueKind.String)
                {
                    queue = queueId.GetString() ?? string.Empty;
                }

                if (root.TryGetProperty("cbReceiptReference", out var referenceElement) && referenceElement.ValueKind == JsonValueKind.String)
                {
                    reference = referenceElement.GetString() ?? string.Empty;
                }

                if (root.TryGetProperty("ftReceiptCase", out var caseElement) && caseElement.ValueKind == JsonValueKind.Number)
                {
                    receiptCase = caseElement.TryGetInt64(out var signed) ? signed : unchecked((long)caseElement.GetUInt64());
                }

                if (root.TryGetProperty("cbReceiptMoment", out var moment) && moment.ValueKind == JsonValueKind.String && moment.GetString() is { } text)
                {
                    momentText = text;
                }

                if (root.TryGetProperty("cbChargeItems", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in items.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object
                            || !item.TryGetProperty("Amount", out var amount) || !amount.TryGetDecimal(out var value)
                            || !item.TryGetProperty("VATRate", out var rate) || !rate.TryGetDecimal(out var vat))
                        {
                            continue;
                        }

                        switch (vat)
                        {
                            case 20: normal += value; break;
                            case 10: reduced1 += value; break;
                            case 13: reduced2 += value; break;
                            case 0: zero += value; break;
                            case 19: special += value; break;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable body is signed as an empty receipt.
        }

        if (!DateTime.TryParse(momentText, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
        {
            momentText = FallbackMoment;
            parsed = DateTime.Parse(FallbackMoment, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        }

        return new ParsedRequest(queue, momentText, parsed, normal, reduced1, reduced2, zero, special, reference, receiptCase);
    }
}
