using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Labels;

/// <summary>
/// Who may call the label endpoints (feature 006, T035, contracts/openapi.yaml "Permissions"): <c>labels.print</c> for User and Admin,
/// the app role <c>LabelConnector</c> for the connector endpoints only. A user token never satisfies the connector policy and a connector
/// token never satisfies a user permission policy (deny by default in both directions).
/// </summary>
public sealed class LabelAuthMatrixTests : IClassFixture<KilianFactory>
{
    private const string ConnectorJobUrl = "/api/printer-connector/jobs/6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b";
    private const string ConnectorResultUrl = "/api/printer-connector/jobs/6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b/result";

    private readonly KilianFactory _factory;

    public LabelAuthMatrixTests(KilianFactory factory) => _factory = factory;

    /// <summary>Sends a request to a label endpoint with a body that is valid for it, so only authorization decides the outcome.</summary>
    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (url == LabelApi.PrintUrl)
        {
            request.Content = ArticleApi.Json("{\"jobId\":\"0b7a6f3e-1c2d-4e5f-9a8b-7c6d5e4f3a2b\",\"printerId\":\"8d2e4f60-5a7b-4c9d-8e1f-2a3b4c5d6e7f\",\"items\":[{\"articleId\":\"6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b\",\"count\":1}]}");
        }
        else if (url == ConnectorResultUrl)
        {
            request.Content = ArticleApi.Json("{\"outcome\":\"sent\"}");
        }

        return client.SendAsync(request);
    }

    [Theory]
    [InlineData("POST", LabelApi.PrintUrl)]
    [InlineData("GET", "/api/printer-connector/negotiate")]
    [InlineData("GET", ConnectorJobUrl)]
    [InlineData("POST", ConnectorResultUrl)]
    public async Task NoToken_Returns401(string method, string url)
    {
        using var anonymous = _factory.CreateClientAs(Caller.Anonymous);

        using var response = await Send(anonymous, method, url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NoRole_Returns403OnPrint()
    {
        using var noRole = _factory.CreateClientAs(Caller.NoRole);

        using var response = await Send(noRole, "POST", LabelApi.PrintUrl);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.Admin)]
    public async Task UserAndAdmin_MayPrint(Caller caller)
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        var api = new LabelApi(_factory);
        var seed = await api.SeedMasterData(admin);
        var article = await api.CreateArticle(admin, seed);
        using var client = _factory.CreateClientAs(caller);
        var body = LabelApi.PrintBody(Guid.NewGuid(), (article.Id, 1));

        // The default host has no relay, so the request is authorized and refused at once: the printer is not connected.
        using var response = await client.PostAsync(LabelApi.PrintUrl, ArticleApi.Json(body.ToJsonString()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("printerUnavailable", (await LabelApi.ReadJson(response)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(Caller.User, "GET", "/api/printer-connector/negotiate")]
    [InlineData(Caller.User, "GET", ConnectorJobUrl)]
    [InlineData(Caller.User, "POST", ConnectorResultUrl)]
    [InlineData(Caller.Admin, "GET", "/api/printer-connector/negotiate")]
    [InlineData(Caller.Admin, "GET", ConnectorJobUrl)]
    [InlineData(Caller.Admin, "POST", ConnectorResultUrl)]
    public async Task UserToken_OnConnectorEndpoints_Returns403(Caller caller, string method, string url)
    {
        using var client = _factory.CreateClientAs(caller);

        using var response = await Send(client, method, url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ConnectorToken_OnPrint_Returns403()
    {
        using var connector = _factory.CreateClientAs(Caller.LabelConnector);

        using var response = await Send(connector, "POST", LabelApi.PrintUrl);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ConnectorToken_OnArticles_Returns403()
    {
        using var connector = _factory.CreateClientAs(Caller.LabelConnector);

        using var list = await connector.GetAsync(ArticleApi.Url);
        using var one = await connector.GetAsync($"{ArticleApi.Url}/6f1c2a0e-3b4d-4e5f-8a9b-0c1d2e3f4a5b");

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, one.StatusCode);
    }

    [Fact]
    public async Task ConnectorToken_WithoutPrinterAssertion_IsRefusedByTheConnectorEndpoints()
    {
        using var connector = _factory.CreateClientAs(Caller.LabelConnector);

        using var negotiate = await connector.GetAsync("/api/printer-connector/negotiate");
        using var job = await connector.GetAsync(ConnectorJobUrl);
        using var result = await Send(connector, "POST", ConnectorResultUrl);

        foreach (var response in new[] { negotiate, job, result })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("printerAssertionInvalid", (await LabelApi.ReadJson(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task ConnectorToken_WithPrinterAssertion_IsAcceptedByTheConnectorEndpoints()
    {
        using var factory = LabelApi.NewRelayFactory();
        using var connector = new LabelApi(factory).Connector();

        using var negotiate = await connector.GetAsync("/api/printer-connector/negotiate");
        using var job = await connector.GetAsync(ConnectorJobUrl);
        using var result = await Send(connector, "POST", ConnectorResultUrl);

        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);
        Assert.Equal(HttpStatusCode.Gone, job.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
    }
}
