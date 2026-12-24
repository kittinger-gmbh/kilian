using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Fiscal;

/// <summary>The kinds of failure of a call to the fiskaltrust cloud cashbox (research R26).</summary>
public enum FiscalCloudErrorKind
{
    /// <summary>Signing is off or a value is missing; nothing was sent.</summary>
    NotConfigured,

    /// <summary>Network, TLS, timeout (10 s) or a 5xx answer: the row stays pending.</summary>
    Unreachable,

    /// <summary>401 or 403: the cashbox id or access token is wrong or revoked.</summary>
    CredentialsRejected,

    /// <summary>429: the burst limit. <see cref="FiscalCloudException.RetryAfter"/> carries the server's wait when it sent one.</summary>
    RateLimited,

    /// <summary>Any other answer, such as 400: the request itself is wrong.</summary>
    BadRequest,
}

/// <summary>
/// A call failed. The message is fixed text per kind: it never holds a header value, the body, the cashbox id or the token.
/// </summary>
public sealed class FiscalCloudException(FiscalCloudErrorKind kind, int? statusCode = null, TimeSpan? retryAfter = null, string? responseBody = null) : Exception(MessageFor(kind))
{
    public FiscalCloudErrorKind Kind { get; } = kind;

    /// <summary>The HTTP status when the cloud answered; <c>null</c> for network errors and NotConfigured.</summary>
    public int? StatusCode { get; } = statusCode;

    /// <summary>The <c>Retry-After</c> of a 429 answer, when the cloud sent one.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>
    /// The body of a <see cref="FiscalCloudErrorKind.BadRequest"/> answer (at most 64 KB), kept for the request record and for a lookup that finds nothing. It is data, not part of the message: it is
    /// never logged.
    /// </summary>
    public string? ResponseBody { get; } = responseBody;

    private static string MessageFor(FiscalCloudErrorKind kind) => kind switch
    {
        FiscalCloudErrorKind.NotConfigured => "The fiskaltrust cloud cashbox is not configured.",
        FiscalCloudErrorKind.Unreachable => "The fiskaltrust cloud cashbox is unreachable.",
        FiscalCloudErrorKind.CredentialsRejected => "The fiskaltrust cloud cashbox rejected the credentials.",
        FiscalCloudErrorKind.RateLimited => "The fiskaltrust cloud cashbox is rate limiting requests.",
        _ => "The fiskaltrust cloud cashbox rejected the request.",
    };
}

/// <summary>An answer that is passed back unchanged: <c>200</c> (new or replayed), <c>201</c> or <c>409</c>.</summary>
public sealed record FiscalCloudResponse(int StatusCode, string Body);

/// <summary>
/// Calls fiskaltrust's cloud cashbox (PosSystem API v2) directly over HTTPS: <c>POST /echo</c>, <c>POST /sign</c> and
/// <c>POST /journal</c> (feature 012, research R26, spec FR-007 and FR-008). The body is frozen when it is recorded; the only change
/// made here is the <c>ftCashBoxID</c> placeholder, replaced with the configured cashbox id in the outgoing request.
/// </summary>
public sealed class FiscalCloudClient(HttpClient http, IOptions<FiscalCloudOptions> options, ILogger<FiscalCloudClient> logger)
{
    private const string Echo = "echo";
    private const string Sign = "sign";
    private const string Journal = "journal";
    private const int MaxErrorBodyLength = 64 * 1024;

    private static readonly string PlaceholderField = $"\"ftCashBoxID\":\"{FiscalRequestBuilder.CashBoxPlaceholder}\"";

    /// <summary>Sends an empty echo to check the credentials and the connection (the status of R26).</summary>
    public Task<FiscalCloudResponse> EchoAsync(CancellationToken cancellationToken) =>
        SendAsync(Echo, "{}", Guid.NewGuid(), cancellationToken);

    /// <summary>Sends a frozen receipt request; <paramref name="operationId"/> is its <c>x-operation-id</c> (the transaction id, or the lookup or late id).</summary>
    public Task<FiscalCloudResponse> SignAsync(string body, Guid operationId, CancellationToken cancellationToken) =>
        SendAsync(Sign, body, operationId, cancellationToken);

    /// <summary>Sends a frozen journal request.</summary>
    public Task<FiscalCloudResponse> JournalAsync(string body, CancellationToken cancellationToken) =>
        SendAsync(Journal, body, Guid.NewGuid(), cancellationToken);

    private async Task<FiscalCloudResponse> SendAsync(string operation, string frozenBody, Guid operationId, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new FiscalCloudException(FiscalCloudErrorKind.NotConfigured);
        }

        var cashBoxId = settings.CashBoxId!;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{settings.BaseUrl!.TrimEnd('/')}/{operation}")
        {
            Content = new StringContent(ReplaceCashBoxPlaceholder(frozenBody, cashBoxId), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-cashbox-id", cashBoxId);
        request.Headers.Add("x-cashbox-accesstoken", settings.AccessToken!);
        request.Headers.Add("x-possystem-id", settings.PosSystemId!);
        request.Headers.Add("x-operation-id", operationId.ToString("D"));

        var started = Stopwatch.GetTimestamp();
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var status = (int)response.StatusCode;
            logger.LogInformation("Fiscal cloud call {Operation} answered {StatusCode} after {ElapsedMs} ms", operation, status, Elapsed(started));
            if (status is 200 or 201 or 409)
            {
                return new FiscalCloudResponse(status, WithoutCashBoxId(await response.Content.ReadAsStringAsync(cancellationToken), cashBoxId));
            }

            var errorBody = status is 401 or 403 or 429 or >= 500 ? null : Truncate(WithoutCashBoxId(await response.Content.ReadAsStringAsync(cancellationToken), cashBoxId));
            throw Failure(status, RetryAfterOf(response), errorBody);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The 10 s call timeout of the typed client, not the caller's cancellation.
            logger.LogWarning("Fiscal cloud call {Operation} timed out after {ElapsedMs} ms", operation, Elapsed(started));
            throw new FiscalCloudException(FiscalCloudErrorKind.Unreachable);
        }
        catch (HttpRequestException)
        {
            // The exception text is not logged or chained: it can carry the URL or transport details.
            logger.LogWarning("Fiscal cloud call {Operation} failed without an answer after {ElapsedMs} ms", operation, Elapsed(started));
            throw new FiscalCloudException(FiscalCloudErrorKind.Unreachable);
        }
    }

    /// <summary>
    /// The answer without the cashbox id: the cloud echoes it (<c>ftCashBoxID</c>) and KILIAN stores the answers verbatim (<c>FiscalRequests.ResponseBody</c>),
    /// so the id is replaced by the placeholder here, before anything is stored or logged (SC-008, plan Principle IV).
    /// </summary>
    internal static string WithoutCashBoxId(string body, string cashBoxId) =>
        body.Replace(cashBoxId, FiscalRequestBuilder.CashBoxPlaceholder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Replaces only the exact <c>"ftCashBoxID"</c> field of the frozen body; a placeholder in any other field stays.</summary>
    internal static string ReplaceCashBoxPlaceholder(string frozenBody, string cashBoxId) =>
        frozenBody.Replace(PlaceholderField, $"\"ftCashBoxID\":\"{cashBoxId}\"", StringComparison.Ordinal);

    private static FiscalCloudException Failure(int status, TimeSpan? retryAfter, string? body) => status switch
    {
        401 or 403 => new FiscalCloudException(FiscalCloudErrorKind.CredentialsRejected, status),
        429 => new FiscalCloudException(FiscalCloudErrorKind.RateLimited, status, retryAfter),
        >= 500 => new FiscalCloudException(FiscalCloudErrorKind.Unreachable, status),
        _ => new FiscalCloudException(FiscalCloudErrorKind.BadRequest, status, responseBody: body),
    };

    private static string Truncate(string body) => body.Length > MaxErrorBodyLength ? body[..MaxErrorBodyLength] : body;

    private static TimeSpan? RetryAfterOf(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        if (retry is null)
        {
            return null;
        }

        if (retry.Delta is { } delta)
        {
            return delta;
        }

        return retry.Date is { } date ? date - DateTimeOffset.UtcNow : null;
    }

    private static long Elapsed(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
}
