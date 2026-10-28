using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

/// <summary>OpenAPI document (contract) generated at build time into <c>openapi.json</c>.</summary>
public static class OpenApiExtensions
{
    private const string SchemeName = "entra";

    public static IServiceCollection AddKilianOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "kilian API";
                document.Info.Version = ReleaseVersion.Current;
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
            });
            options.AddDocumentTransformer((document, _, _) =>
            {
                // The generator emits plain strings; the contract constrains role and permissions to their enums.
                var schemas = document.Components!.Schemas!;
                schemas["Role"] = EnumSchema([Roles.Admin, Roles.User]);
                schemas["Permission"] = EnumSchema(Permissions.All);
                if (schemas.TryGetValue("CurrentUser", out var currentUser) && currentUser.Properties is { } properties)
                {
                    properties["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
                    properties["role"] = new OpenApiSchema
                    {
                        OneOf = [new OpenApiSchemaReference("Role", document), new OpenApiSchema { Type = JsonSchemaType.Null }],
                    };
                    properties["permissions"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Array,
                        Items = new OpenApiSchemaReference("Permission", document),
                    };
                }
                return Task.CompletedTask;
            });
            options.AddDocumentTransformer((document, _, _) =>
            {
                var schemas = document.Components!.Schemas!;
                if (schemas.TryGetValue("AppConfig", out var appConfig) && appConfig.Properties is { } properties)
                {
                    properties["tenantId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
                    properties["clientId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
                    properties["authMode"] = EnumSchema(["msal", "test"]);
                }

                // ProblemDetails responses carry the trace id as an extension member (added at runtime by AddProblemDetails).
                if (schemas.TryGetValue("ProblemDetails", out var problem) && problem.Properties is { } problemProperties)
                {
                    problemProperties["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String };
                }

                // Health probes are mapped by the health check middleware, which the generator does not see.
                document.Paths["/health/live"] = ProbePath("getLiveness", "Process is running", null);
                document.Paths["/health/ready"] = ProbePath(
                    "getReadiness",
                    "Configuration valid and identity provider metadata reachable",
                    "Not ready");
                return Task.CompletedTask;
            });
            options.AddOperationTransformer(async (operation, context, cancellationToken) =>
            {
                var body = context.Description.ActionDescriptor.EndpointMetadata.OfType<JsonRequestBodyDocumentation>().FirstOrDefault();
                if (body is not null)
                {
                    var schema = await context.GetOrCreateSchemaAsync(body.BodyType, null, cancellationToken);
                    var name = body.BodyType.Name;
                    context.Document!.AddComponent(name, schema);
                    operation.RequestBody = new OpenApiRequestBody
                    {
                        Required = true,
                        Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/json"] = new() { Schema = new OpenApiSchemaReference(name, context.Document) },
                        },
                    };
                }

                var anonymous = context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any();
                if (anonymous)
                {
                    operation.Security = [];
                }
            });
        });
        return services;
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
