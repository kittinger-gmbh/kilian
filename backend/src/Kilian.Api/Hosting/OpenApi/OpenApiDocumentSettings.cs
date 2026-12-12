using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    private static Task ApplyDocumentInfo(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info.Title = "kilian API";
        document.Info.Version = "0.1.0";
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.OAuth2,
            Flows = new OpenApiOAuthFlows
            {
                AuthorizationCode = new OpenApiOAuthFlow
                {
                    AuthorizationUrl = new Uri("https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/authorize"),
                    TokenUrl = new Uri("https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/token"),
                    Scopes = new Dictionary<string, string>
                    {
                        ["api://{clientId}/access_as_user"] = "Access kilian as the signed-in user",
                    },
                },
            },
        };
        document.Security =
        [
            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SchemeName, document)] = [] },
        ];
        return Task.CompletedTask;
    }

    private static OpenApiPathItem ProbePath(string operationId, string okDescription, string? unavailableDescription)
    {
        var responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Description = okDescription } };
        if (unavailableDescription is not null)
        {
            responses["503"] = new OpenApiResponse { Description = unavailableDescription };
        }

        return new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Get] = new() { OperationId = operationId, Responses = responses, Security = [] },
            },
        };
    }
    private static OpenApiSchema EnumSchema(IEnumerable<string> values) => new()
    {
        Type = JsonSchemaType.String,
        Enum = [.. values.Select(v => (JsonNode)JsonValue.Create(v)!)],
    };
}
