using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kilian.Api.SumUp;

/// <summary>
/// The SumUp Cloud API client behind <see cref="ISumUpClient"/> (contracts/sumup.md). A typed <see cref="HttpClient"/> with a 10 s timeout
/// (set at registration). One retry after 1 s for <c>GET</c>s on 429 and 5xx only. Logs one structured <c>SumUpCall</c> line per attempt;
/// SumUp free text is logged at Debug only; the API key, the affiliate key and passcodes are never logged or returned.
/// </summary>
public sealed class SumUpClient : ISumUpClient
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    private readonly HttpClient _http;
    private readonly SumUpOptions _options;
    private readonly ILogger<SumUpClient> _logger;

    public SumUpClient(HttpClient http, IOptions<SumUpOptions> options, ILogger<SumUpClient> logger)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private string Merchant => $"/v0.1/merchants/{Uri.EscapeDataString(_options.MerchantCode ?? string.Empty)}";

    private string Reader(string readerId) => $"{Merchant}/readers/{Uri.EscapeDataString(readerId)}";

    public async Task<SumUpResult<SumUpReader>> PairReaderAsync(string pairingCode, string name, CancellationToken cancellationToken)
    {
        var outcome = await ExecuteAsync(SumUpOperation.PairReader, HttpMethod.Post, $"{Merchant}/readers",
            new { pairing_code = pairingCode, name }, cancellationToken);
        if (outcome.Failure is not null)
        {
            return SumUpResult<SumUpReader>.Fail(outcome.Failure);
        }

        return Read(SumUpOperation.PairReader, outcome.Body, root =>
        {
            var device = root.TryGetProperty("device", out var element) ? element : default;
            return new SumUpReader(
                root.GetProperty("id").GetString()!,
                OptionalString(device, "identifier"),
                OptionalString(device, "model"));
        });
    }

    public async Task<SumUpResult<bool>> RenameReaderAsync(string readerId, string name, CancellationToken cancellationToken)
    {
        var outcome = await ExecuteAsync(SumUpOperation.RenameReader, HttpMethod.Patch, Reader(readerId), new { name }, cancellationToken);
        return outcome.Failure is null ? SumUpResult<bool>.Ok(true) : SumUpResult<bool>.Fail(outcome.Failure);
    }

    public async Task<SumUpResult<bool>> DeleteReaderAsync(string readerId, CancellationToken cancellationToken)
    {
        var outcome = await ExecuteAsync(SumUpOperation.DeleteReader, HttpMethod.Delete, Reader(readerId), null, cancellationToken);

        // A reader SumUp no longer knows is removed already: that is the goal of the call.
        if (outcome.Failure is null || outcome.Status == 404)
        {
            return SumUpResult<bool>.Ok(true);
        }

        return SumUpResult<bool>.Fail(outcome.Failure);
    }

    public async Task<SumUpResult<bool>> SetMenuLockAsync(string readerId, string passcode, CancellationToken cancellationToken)
    {
        // The request body carries the passcode: it is never logged (ExecuteAsync logs the operation and status only).
        var body = new { menu_lock = new { enabled = true, passcode } };
        var outcome = await ExecuteAsync(SumUpOperation.SetMenuLock, HttpMethod.Patch, $"{Reader(readerId)}/settings", body, cancellationToken);
        return outcome.Failure is null ? SumUpResult<bool>.Ok(true) : SumUpResult<bool>.Fail(outcome.Failure);
    }

    public async Task<SumUpResult<ReaderStatus>> GetStatusAsync(string readerId, CancellationToken cancellationToken)
    {
        var outcome = await ExecuteAsync(SumUpOperation.GetStatus, HttpMethod.Get, $"{Reader(readerId)}/status", null, cancellationToken);
        if (outcome.Failure is not null)
        {
            return SumUpResult<ReaderStatus>.Fail(outcome.Failure);
        }

        // The status is wrapped in `data`; battery_level is a percentage (0–100).
        return Read(SumUpOperation.GetStatus, outcome.Body, root =>
        {
            var data = root.TryGetProperty("data", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object ? wrapped : root;
            return new ReaderStatus(
                data.GetProperty("status").GetString()!,
                OptionalString(data, "state"),
                OptionalString(data, "firmware_version"),
                data.TryGetProperty("battery_level", out var battery) && battery.ValueKind == JsonValueKind.Number ? battery.GetDecimal() : null,
                OptionalString(data, "connection_type"),
                data.TryGetProperty("last_activity", out var activity) && activity.ValueKind == JsonValueKind.String
                    ? DateTimeOffset.Parse(activity.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    : null);
        });
    }

    public async Task<SumUpResult<SumUpCheckout>> CreateCheckoutAsync(string readerId, CheckoutRequest request, CancellationToken cancellationToken)
    {
        // No return_url and no tip_rates; payment_type is omitted (card). The affiliate key is in the body, never in a log.
        var body = new
        {
            total_amount = new { currency = "EUR", value = request.Cents, minor_unit = MinorUnits.EuroMinorUnit },
            description = request.Description,
            affiliate = new
            {
                app_id = _options.AffiliateAppId,
                key = _options.AffiliateKey,
                foreign_transaction_id = request.ForeignTransactionId,
            },
        };
        var outcome = await ExecuteAsync(SumUpOperation.CreateCheckout, HttpMethod.Post, $"{Reader(readerId)}/checkout", body, cancellationToken);
        if (outcome.Failure is not null)
        {
            return SumUpResult<SumUpCheckout>.Fail(outcome.Failure);
        }

        return Read(SumUpOperation.CreateCheckout, outcome.Body, root =>
        {
            var data = root.GetProperty("data");
            return new SumUpCheckout(data.GetProperty("checkout_id").GetString()!, OptionalString(data, "client_transaction_id"));
        });
    }

    public async Task<SumUpResult<SumUpCheckoutState>> GetCheckoutAsync(string readerId, string checkoutId, CancellationToken cancellationToken)
    {
        var path = $"{Reader(readerId)}/checkout/{Uri.EscapeDataString(checkoutId)}";
        var outcome = await ExecuteAsync(SumUpOperation.GetCheckout, HttpMethod.Get, path, null, cancellationToken);
        if (outcome.Failure is not null)
        {
            return SumUpResult<SumUpCheckoutState>.Fail(outcome.Failure);
        }

        return Read(SumUpOperation.GetCheckout, outcome.Body, root =>
        {
            var data = root.GetProperty("data");
            return new SumUpCheckoutState(
                ParseCheckoutStatus(data.GetProperty("status").GetString()),
                OptionalString(data, "payment_failure_reason"),
                OptionalAmount(data, "total_amount"));
        });
    }

    public async Task<SumUpResult<bool>> TerminateAsync(string readerId, CancellationToken cancellationToken)
    {
        var outcome = await ExecuteAsync(SumUpOperation.Terminate, HttpMethod.Post, $"{Reader(readerId)}/terminate", null, cancellationToken);
        return outcome.Failure is null ? SumUpResult<bool>.Ok(true) : SumUpResult<bool>.Fail(outcome.Failure);
    }

    public async Task<SumUpResult<SumUpTransaction?>> FindTransactionAsync(string clientTransactionId, CancellationToken cancellationToken)
    {
        var path = $"/v2.1/merchants/{Uri.EscapeDataString(_options.MerchantCode ?? string.Empty)}/transactions?client_transaction_id={Uri.EscapeDataString(clientTransactionId)}";
        var outcome = await ExecuteAsync(SumUpOperation.FindTransaction, HttpMethod.Get, path, null, cancellationToken);
        if (outcome.Status == 404)
        {
            // {"error_code":"NOT_FOUND"}: SumUp has no transaction for this id (yet). Not an unpaired reader.
            return SumUpResult<SumUpTransaction?>.Ok(null);
        }

        if (outcome.Failure is not null)
        {
            return SumUpResult<SumUpTransaction?>.Fail(outcome.Failure);
        }

        // "Retrieve a transaction" answers with the transaction object itself (developer.sumup.com/api/transactions/get).
        return Read<SumUpTransaction?>(SumUpOperation.FindTransaction, outcome.Body, item =>
        {
            var card = item.TryGetProperty("card", out var cardElement) ? cardElement : default;
            return new SumUpTransaction(
                item.GetProperty("id").GetString()!,
                OptionalString(item, "transaction_code"),
                item.GetProperty("status").GetString()!,
                MinorUnits.FromSumUp(item.GetProperty("amount").GetDecimal()),
                item.TryGetProperty("timestamp", out var timestamp) && timestamp.ValueKind == JsonValueKind.String
                    ? DateTimeOffset.Parse(timestamp.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    : null,
                CardScheme(OptionalString(card, "type")),
                CardDigits(OptionalString(card, "last_4_digits")));
        });
    }

    /// <summary>The card scheme as reported (<c>VISA</c>); <c>null</c> when empty or longer than the 20 characters that are stored.</summary>
    private static string? CardScheme(string? value) =>
        value is { Length: > 0 and <= 20 } && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>The last four digits; anything but exactly four digits is <c>null</c> (never more of a card number is kept).</summary>
    private static string? CardDigits(string? value) =>
        value is { Length: 4 } && value.All(char.IsAsciiDigit) ? value : null;

    public async Task<SumUpResult<bool>> RefundAsync(string transactionId, CancellationToken cancellationToken)
    {
        var path = $"/v1.0/merchants/{Uri.EscapeDataString(_options.MerchantCode ?? string.Empty)}/payments/{Uri.EscapeDataString(transactionId)}/refunds";
        var outcome = await ExecuteAsync(SumUpOperation.Refund, HttpMethod.Post, path, null, cancellationToken);
        return outcome.Failure is null ? SumUpResult<bool>.Ok(true) : SumUpResult<bool>.Fail(outcome.Failure);
    }

    /// <summary>The documented checkout statuses; anything else is an unparsable answer.</summary>
    private static SumUpCheckoutStatus ParseCheckoutStatus(string? value) => value?.ToLowerInvariant() switch
    {
        "pending" => SumUpCheckoutStatus.Pending,
        "successful" => SumUpCheckoutStatus.Successful,
        "failed" => SumUpCheckoutStatus.Failed,
        "cancelled" => SumUpCheckoutStatus.Cancelled,
        _ => throw new InvalidOperationException("Unknown checkout status."),
    };

    /// <summary>An amount as SumUp sends it, <c>{ value, minor_unit }</c> (or a plain number of euros), in euros; <c>null</c> when absent or not EUR-shaped.</summary>
    private static decimal? OptionalAmount(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        try
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var cents) && cents.TryGetInt64(out var minor))
            {
                var unit = value.TryGetProperty("minor_unit", out var unitElement) && unitElement.TryGetInt32(out var parsed) ? parsed : MinorUnits.EuroMinorUnit;
                return MinorUnits.FromSumUp(minor, unit);
            }

            return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var euros) ? MinorUnits.FromSumUp(euros) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? OptionalString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Reads a success body; a body that does not have the documented shape is an unparsable answer (serviceUnavailable).</summary>
    private SumUpResult<T> Read<T>(SumUpOperation operation, string? body, Func<JsonElement, T> read)
    {
        try
        {
            using var document = JsonDocument.Parse(body ?? string.Empty);
            return SumUpResult<T>.Ok(read(document.RootElement));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // The shape (field names and JSON kinds, never values) shows what SumUp sent when it does not match the contract.
            _logger.LogWarning("SumUpUnreadable {Operation} {Exception} {Shape}", operation, exception.GetType().Name, ShapeOf(body));
            return SumUpResult<T>.Fail(new SumUpFailure("serviceUnavailable"));
        }
    }

    /// <summary>The structure of a JSON answer without its values: <c>data{status:String,battery_level:Number}</c>; arrays show their first item.</summary>
    internal static string ShapeOf(string? body)
    {
        try
        {
            using var document = JsonDocument.Parse(body ?? string.Empty);
            return Shape(document.RootElement, 0);
        }
        catch (JsonException)
        {
            return "notJson";
        }

        // The root object is written without braces, nested objects with them; depth is capped.
        static string Shape(JsonElement element, int depth)
        {
            if (depth >= 4)
            {
                return element.ValueKind.ToString();
            }

            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var members = string.Join(",", element.EnumerateObject().Select(member =>
                        member.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                            ? member.Name + Shape(member.Value, depth + 1)
                            : $"{member.Name}:{member.Value.ValueKind}"));
                    return depth == 0 ? members : "{" + members + "}";
                case JsonValueKind.Array:
                    return "[" + (element.GetArrayLength() > 0 ? Shape(element[0], depth + 1) : "") + "]";
                default:
                    return element.ValueKind.ToString();
            }
        }
    }

    private sealed record Outcome(int Status, string? Body, SumUpFailure? Failure);

    /// <summary>
    /// One SumUp call with the retry rule (GET only, 429 and 5xx, one retry after 1 s), the error mapping and the <c>SumUpCall</c> log line.
    /// Transport errors and timeouts map to serviceUnavailable without a retry.
    /// </summary>
    private async Task<Outcome> ExecuteAsync(SumUpOperation operation, HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _logger.LogError("SumUpCall {Operation} {StatusCode} {ErrorCode} {DurationMs}", operation, 0, "configuration", 0);
            return new Outcome(0, null, new SumUpFailure("configuration"));
        }

        var json = body is null ? null : JsonSerializer.Serialize(body);
        for (var attempt = 1; ; attempt++)
        {
            var started = Stopwatch.GetTimestamp();
            int status;
            string? text;
            SumUpFailure? failure = null;

            using var request = new HttpRequestMessage(method, path)
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey) },
            };
            if (json is not null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            try
            {
                using var response = await _http.SendAsync(request, cancellationToken);
                status = (int)response.StatusCode;
                text = await response.Content.ReadAsStringAsync(cancellationToken);
            }
            catch (HttpRequestException)
            {
                status = 0;
                text = null;
                failure = new SumUpFailure("serviceUnavailable");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // HttpClient's 10 s timeout surfaces as a TaskCanceledException while our token is not cancelled.
                status = 0;
                text = null;
                failure = new SumUpFailure("serviceUnavailable");
            }

            if (failure is null && status is >= 200 and < 300)
            {
                LogCall(operation, status, null, started);
                return new Outcome(status, text, null);
            }

            failure ??= SumUpError.Map(operation, status, text);

            if (method == HttpMethod.Get && attempt == 1 && (status == 429 || status >= 500))
            {
                LogCall(operation, status, failure.Code, started);
                await Task.Delay(RetryDelay, cancellationToken);
                continue;
            }

            LogCall(operation, status, failure.Code, started);
            if (status > 0 && SumUpError.Describe(text) is { } sumUpCode)
            {
                // SumUp's own error code (not its text) shows which refusal it was when the mapping does not know it.
                _logger.LogWarning("SumUpError {Operation} {StatusCode} {SumUpCode}", operation, status, sumUpCode);
            }

            if (failure.Unpaired)
            {
                _logger.LogWarning("SumUp reports the reader as not paired (operation {Operation})", operation);
            }

            if (!string.IsNullOrEmpty(text))
            {
                _logger.LogDebug("SumUp text for {Operation}: {SumUpText}", operation, text);
            }

            return new Outcome(status, text, failure);
        }
    }

    private void LogCall(SumUpOperation operation, int status, string? errorCode, long started)
    {
        var duration = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var level = status is 401 or 403
            ? LogLevel.Error
            : errorCode is null ? LogLevel.Information : LogLevel.Warning;
        _logger.Log(level, "SumUpCall {Operation} {StatusCode} {ErrorCode} {DurationMs}", operation, status, errorCode ?? "ok", duration);
    }
}
