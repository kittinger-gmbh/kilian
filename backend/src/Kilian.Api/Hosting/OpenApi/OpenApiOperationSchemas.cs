using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    private static async Task ApplyOperationSchemas(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var body = context.Description.ActionDescriptor.EndpointMetadata.OfType<JsonRequestBodyDocumentation>().FirstOrDefault();
        if (body is not null)
        {
            var schema = await context.GetOrCreateSchemaAsync(body.BodyType, null, cancellationToken);
            var name = FiscalSchemaName(body.BodyType) ?? body.BodyType.Name;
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

        if (operation.OperationId == "cancelSale")
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new()
                    {
                        Schema = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Required = new HashSet<string> { "id" },
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid", Description = "Client-generated id of the cancellation" },
                            },
                        },
                    },
                },
            };
        }

        if (operation.OperationId == "bookInventoryRun")
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new()
                    {
                        Schema = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Required = new HashSet<string> { "expectedArticleCount", "expectedValueChange" },
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                ["expectedArticleCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Minimum = "0" },
                                ["expectedValueChange"] = new OpenApiSchema { Type = JsonSchemaType.Number },
                            },
                        },
                    },
                },
            };
        }

        if (operation.OperationId == "createInventoryEntry")
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new() { Schema = new OpenApiSchemaReference("InventoryEntryCreate", context.Document!) },
                },
            };
        }

        if (operation.OperationId == "updateInventoryEntry")
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new() { Schema = new OpenApiSchemaReference("InventoryEntryInput", context.Document!) },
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

        foreach (var query in context.Description.ActionDescriptor.EndpointMetadata.OfType<QueryDocumentation>())
        {
            operation.Parameters ??= [];
            foreach (var parameter in query.Parameters)
            {
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = parameter.Name,
                    In = ParameterLocation.Query,
                    Required = false,
                    Description = parameter.Description,
                    Schema = new OpenApiSchema { Type = parameter.Type },
                });
            }
        }

        var anonymous = context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any();
        if (anonymous)
        {
            operation.Security = [];
        }
    }
}
