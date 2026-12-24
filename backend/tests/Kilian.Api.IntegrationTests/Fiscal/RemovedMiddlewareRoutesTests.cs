using System.Net;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>The middleware connection and the fiscal connector are gone (feature 012, T131, research R26): their routes are not mapped any more.</summary>
public sealed class RemovedMiddlewareRoutesTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewFactory();

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("GET", "/api/fiscal/middleware-connection")]
    [InlineData("PUT", "/api/fiscal/middleware-connection/certificate")]
    [InlineData("DELETE", "/api/fiscal/middleware-connection/certificate")]
    [InlineData("GET", "/api/fiscal/middleware-connection/history")]
    [InlineData("POST", "/api/fiscal-connector/negotiate")]
    [InlineData("PUT", "/api/fiscal-connector/state")]
    [InlineData("GET", "/api/fiscal-connector/queues/00000000-0000-0000-0000-000000000001/next")]
    [InlineData("PUT", "/api/fiscal-connector/requests/00000000-0000-0000-0000-000000000001/result")]
    [InlineData("GET", "/api/fiscal-connector/probes/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/fiscal-connector/exports/00000000-0000-0000-0000-000000000001")]
    public async Task TheRoute_Answers404(string method, string path)
    {
        using var client = _factory.CreateClientAs(Caller.Admin);
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
