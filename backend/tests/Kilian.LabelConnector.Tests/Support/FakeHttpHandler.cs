namespace Kilian.LabelConnector.Tests;

internal sealed record RecordedRequest(HttpMethod Method, Uri Url, string? Authorization, string Body, string? PrinterAssertion = null);

/// <summary>An HTTP handler that records each request and answers with <see cref="Respond"/>. Throw to simulate a network error.</summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    public List<RecordedRequest> Requests { get; } = [];

    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body, request.Headers.TryGetValues("Kilian-Printer-Assertion", out var assertion) ? assertion.Single() : null));
        return Respond(request);
    }
}
