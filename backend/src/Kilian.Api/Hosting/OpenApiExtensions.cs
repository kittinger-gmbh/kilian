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
            // The entity is called Vendor; the contract's Vendor schema is the response record.
            options.CreateSchemaReferenceId = type =>
            {
                if (type.Type == typeof(Vendors.VendorResponse))
                {
                    return "Vendor";
                }

                // The API names differ from the entity and helper types behind them.
                if (type.Type == typeof(Vendors.VendorHistoryEntryResponse))
                {
                    return "VendorHistoryEntry";
                }

                if (type.Type == typeof(Vendors.VendorChange))
                {
                    return "VendorHistoryChange";
                }

                if (type.Type == typeof(Vendors.VendorEvent))
                {
                    return "VendorHistoryEvent";
                }

                return OpenApiOptions.CreateDefaultSchemaReferenceId(type);
            };
            options.AddDocumentTransformer((document, _, _) =>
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

                // VendorInput is read by hand and its properties are nullable so that missing values yield error codes
                // instead of a binding failure; the contract still requires both.
                if (schemas.TryGetValue("VendorInput", out var vendorInput) && vendorInput is OpenApiSchema vendorInputSchema)
                {
                    vendorInputSchema.Required = new HashSet<string> { "name", "calculationFactor" };
                }

                if (schemas.TryGetValue("VendorActiveInput", out var activeInput) && activeInput is OpenApiSchema activeInputSchema)
                {
                    activeInputSchema.Required = new HashSet<string> { "isActive" };
                }

                // VendorDetails is a Vendor plus two stamps (contract: allOf), and a change lists one of the tracked fields.
                if (schemas.TryGetValue("VendorDetails", out var details) && details.Properties is { } detailProperties)
                {
                    var extra = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { "created", "lastChanged" },
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["created"] = detailProperties["created"],
                            ["lastChanged"] = detailProperties["lastChanged"],
                        },
                    };
                    schemas["VendorDetails"] = new OpenApiSchema { AllOf = [new OpenApiSchemaReference("Vendor", document), extra] };
                }

                if (schemas.TryGetValue("ChangeStamp", out var stamp))
                {
                    // "by" is left out of the JSON for non-Admins, so only "at" is guaranteed.
                    ((OpenApiSchema)stamp).Required = new HashSet<string> { "at" };
                }

                if (schemas.TryGetValue("VendorHistoryEntry", out var historyEntry) && historyEntry.Properties is { } entryProperties)
                {
                    entryProperties["id"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int64" };
                }

                if (schemas.TryGetValue("VendorHistoryEvent", out var historyEvent))
                {
                    ((OpenApiSchema)historyEvent).Type = JsonSchemaType.String;
                }

                // Only referenced by the (removed) generic property types of VendorChange.
                schemas.Remove("JsonNode");

                if (schemas.TryGetValue("VendorHistoryChange", out var historyChange) && historyChange.Properties is { } changeProperties)
                {
                    changeProperties["field"] = EnumSchema(["name", "calculationFactor", "isActive"]);
                    var any = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Number | JsonSchemaType.Boolean | JsonSchemaType.Null };
                    changeProperties["old"] = any;
                    changeProperties["new"] = any;
                    ((OpenApiSchema)historyChange).Required = new HashSet<string> { "field", "old", "new" };
                }

                // ProblemDetails responses carry the trace id as an extension member (added at runtime by AddProblemDetails).
                foreach (var problemName in new[] { "ProblemDetails", "ValidationProblemDetails" })
                {
                    if (schemas.TryGetValue(problemName, out var problem) && problem.Properties is { } problemProperties)
                    {
                        problemProperties["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String };
                    }
                }

                // Every validation response carries its field errors.
                if (schemas.TryGetValue("ValidationProblemDetails", out var validationProblem))
                {
                    ((OpenApiSchema)validationProblem).Required = new HashSet<string> { "errors" };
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

                if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IfMatchDocumentation>().Any())
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = "If-Match",
                        In = ParameterLocation.Header,
                        Required = true,
                        Description = "The vendor's current ETag, exactly one strong ETag (e.g. `\"00000000000007D1\"`). `*` is treated as missing.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    });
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
