using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Core;
using Microsoft.Extensions.Options;

namespace Kilian.LabelConnector;

/// <summary>
/// KILIAN's label-connector API: the client-credentials token (certificate), the Web PubSub negotiation, the job fetch and the
/// result. The token is cached until five minutes before it expires.
/// </summary>
public sealed class KilianClient : IKilianJobClient, IKilianStateClient, INegotiator
{
    /// <summary>The header that carries the printer assertion on every call (research R2).</summary>
    public const string PrinterAssertionHeader = "Kilian-Printer-Assertion";

    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly TokenCredential _credential;
    private readonly ConnectorOptions _options;
    private readonly Uri _baseUri;
    private readonly TimeProvider _time;
    private readonly PrinterAssertionSigner _signer;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private AccessToken? _token;

    public KilianClient(HttpClient http, TokenCredential credential, IOptions<ConnectorOptions> options, TimeProvider time, PrinterAssertionSigner signer)
    {
        _http = http;
        _credential = credential;
        _options = options.Value;
        _baseUri = new Uri(_options.KilianBaseUrl, UriKind.Absolute);
        _time = time;
        _signer = signer;
    }

    /// <summary>Asks KILIAN for the Web PubSub client URL (<c>GET /api/printer-connector/negotiate</c>, for the asserted printer).</summary>
    public async Task<Uri> NegotiateAsync(CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, "/api/printer-connector/negotiate", cancellationToken);
        using var response = await _http.SendAsync(request, cancellationToken);
        EnsureSuccess(response);

        var negotiation = await response.Content.ReadFromJsonAsync<Negotiation>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("KILIAN's negotiate response has no body.");
        if (string.IsNullOrWhiteSpace(negotiation.Url))
        {
            throw new InvalidDataException("KILIAN's negotiate response has no url.");
        }

        return new Uri(negotiation.Url, UriKind.Absolute);
    }

    /// <inheritdoc />
    public async Task<LabelJobDocument?> FetchJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, $"/api/printer-connector/jobs/{jobId}", cancellationToken);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Gone)
        {
            return null;
        }

        EnsureSuccess(response);

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // The endpoint always compresses the document. A handler that has already decoded it removes the header.
        if (response.Content.Headers.ContentEncoding.Any(encoding => string.Equals(encoding, "gzip", StringComparison.OrdinalIgnoreCase)))
        {
            bytes = Gunzip(bytes);
        }

        return JsonSerializer.Deserialize<LabelJobDocument>(bytes, JsonOptions)
            ?? throw new InvalidDataException("KILIAN's job document is empty.");
    }

    /// <inheritdoc />
    public async Task PostResultAsync(Guid jobId, JobOutcome outcome, JobFailureReason? reason, CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Post, $"/api/printer-connector/jobs/{jobId}/result", cancellationToken);
        request.Content = JsonContent.Create(new JobResultBody(outcome, reason), options: JsonOptions);
        using var response = await _http.SendAsync(request, cancellationToken);
        EnsureSuccess(response);
    }

    /// <inheritdoc />
    public async Task PostCommandResultAsync(Guid commandId, CommandResult result, CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Post, $"/api/printer-connector/commands/{commandId}/result", cancellationToken);
        request.Content = JsonContent.Create(result, options: JsonOptions);
        using var response = await _http.SendAsync(request, cancellationToken);
        EnsureSuccess(response);
    }

    /// <inheritdoc />
    public async Task PutStateAsync(StateReport report, CancellationToken cancellationToken)
    {
        using var request = await CreateRequestAsync(HttpMethod.Put, "/api/printer-connector/state", cancellationToken);
        request.Content = JsonContent.Create(report, options: JsonOptions);
        using var response = await _http.SendAsync(request, cancellationToken);
        EnsureSuccess(response);
    }

    private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken);
        var request = new HttpRequestMessage(method, new Uri(_baseUri, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add(PrinterAssertionHeader, _signer.Create());
        return request;
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (IsFresh(_token))
        {
            return _token!.Value.Token;
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (IsFresh(_token))
            {
                return _token!.Value.Token;
            }

            var context = new TokenRequestContext([_options.KilianScope]);
            _token = await _credential.GetTokenAsync(context, cancellationToken);
            return _token.Value.Token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private bool IsFresh(AccessToken? token) => token is { } value && value.ExpiresOn - RefreshMargin > _time.GetUtcNow();

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"KILIAN answered {(int)response.StatusCode} {response.ReasonPhrase}.",
                null,
                response.StatusCode);
        }
    }

    private static byte[] Gunzip(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private sealed record Negotiation(string? Url);

    private sealed record JobResultBody(JobOutcome Outcome, JobFailureReason? Reason);
}
