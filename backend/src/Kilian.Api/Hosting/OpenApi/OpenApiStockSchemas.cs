using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    /// <summary>
    /// Stock movement schemas (contract: stock-movements). The generator emits plain strings and numbers for the enums and quantities,
    /// nullable references as <c>oneOf</c>, and requires every non-nullable property; the contract names <c>MovementType</c>,
    /// <c>MovementStatus</c> and <c>Quantity</c>, references optional objects directly and lists its own required properties.
    /// </summary>
    private static void ShapeStockSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["MovementType"] = EnumSchema(["delivery", "transfer", "correction", "sale"]);
        schemas["MovementStatus"] = EnumSchema(["draft", "finalized"]);
        schemas["Quantity"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Number,
            Description = "At most three decimals, absolute value ≤ 99999.999; sent and returned as a JSON number",
        };

        void Shape(string name, string[] required, params (string Property, string Target)[] references)
        {
            if (!schemas.TryGetValue(name, out var schema) || schema is not OpenApiSchema shaped)
            {
                return;
            }

            shaped.Required = new HashSet<string>(required);
            foreach (var (property, target) in references)
            {
                if (shaped.Properties?.ContainsKey(property) == true)
                {
                    shaped.Properties[property] = new OpenApiSchemaReference(target, document);
                }
            }
        }

        OpenApiSchema NullableQuantity() =>
            new() { OneOf = [new OpenApiSchemaReference("Quantity", document), new OpenApiSchema { Type = JsonSchemaType.Null }] };

        Shape("LocationRef", ["id", "name", "isActive"]);
        Shape("ReasonRef", ["id", "name", "fixedKind"], ("fixedKind", "FixedKind"));
        Shape("MovementRef", ["id", "type", "status", "createdAt", "effectiveAt", "inventoryRun"], ("type", "MovementType"), ("status", "MovementStatus"));
        Shape("LineArticle", ["id", "name", "isActive", "mainEan"]);
        Shape("MovementStamp", ["at", "by"]);
        Shape(
            "StockMovementLine",
            ["id", "article", "articleName", "hasStock"],
            ("location", "LocationRef"),
            ("quantity", "Quantity"),
            ("baseStock", "Quantity"),
            ("available", "Quantity"));
        Shape(
            "StockMovement",
            ["id", "type", "status", "reason", "lines", "created", "lastChanged", "effectiveAt", "inventoryRun", "registerTransaction", "etag"],
            ("type", "MovementType"),
            ("status", "MovementStatus"),
            ("vendor", "VendorRef"),
            ("registerTransaction", "RegisterTransactionLink"),
            ("sourceLocation", "LocationRef"),
            ("destinationLocation", "LocationRef"),
            ("reverts", "MovementRef"),
            ("revertedBy", "MovementRef"),
            ("created", "MovementStamp"),
            ("lastChanged", "MovementStamp"),
            ("finalized", "MovementStamp"));
        // The list (research R11): a row and the two sections; the row's vendor, creator and revert are optional.
        Shape(
            "StockMovementListItem",
            ["id", "type", "status", "createdAt", "date", "reason", "sources", "destinations", "totalQuantity", "effectiveAt", "inventoryRun", "registerTransaction"],
            ("type", "MovementType"),
            ("status", "MovementStatus"),
            ("vendor", "VendorRef"),
            ("registerTransaction", "RegisterTransactionLink"),
            ("totalQuantity", "Quantity"),
            ("revertedBy", "MovementRef"));
        Shape("StockMovementList", ["open", "finalized"]);
        // The evaluation of an inventory run (feature 007, US5): money and quantities reference their schemas, every property is required.
        schemas["ValueBasis"] = EnumSchema(["valuation", "buyingPrice"]);
        Shape(
            "EvaluationRow",
            ["article", "vendor", "calculationFactor", "unitValue", "valueBasis", "stock", "counted", "difference", "countedValue", "valuations"],
            ("unitValue", "Money"),
            ("valueBasis", "ValueBasis"),
            ("stock", "Quantity"),
            ("counted", "Quantity"),
            ("difference", "Quantity"),
            ("countedValue", "Money"));
        Shape(
            "EvaluationSummary",
            ["articleCount", "countedValue", "stockValue", "differenceValue"],
            ("countedValue", "Money"),
            ("stockValue", "Money"),
            ("differenceValue", "Money"));
        Shape("InventoryEvaluation", ["rows", "page", "pageSize", "pageCount", "matchCount", "totalCount", "stockAt", "stockIsCurrent", "frozen", "summary", "options"]);
        Shape("EvaluationArticleRef", ["id", "name", "manufacturerNumber", "isActive", "eans"]);
        Shape(
            "EvaluationValuation",
            ["unitValue", "isAdjusted", "counted", "countedValue"],
            ("unitValue", "Money"),
            ("counted", "Quantity"),
            ("countedValue", "Money"));
        Shape("EvaluationVendorRef", ["name"]);
        Shape("StockMovementDocument", ["lines"]);
        Shape("StockMovementCreate", ["type", "lines"], ("type", "MovementType"));
        // The article's stock (feature 005, US4): the total and, with a location, the stock there, both as Quantity.
        // ArticleDetails is generated flat (not as an allOf of Article), so both get the property.
        foreach (var articleName in new[] { "Article", "ArticleDetails" })
        {
            if (schemas.TryGetValue(articleName, out var article) && article is OpenApiSchema articleSchema && articleSchema.Properties is { } articleProperties)
            {
                if (articleProperties.ContainsKey("stockTotal"))
                {
                    // null for a commission article, which has no stock (feature 017).
                    articleProperties["stockTotal"] = NullableQuantity();
                }

                articleProperties["stockAtLocation"] = new OpenApiSchemaReference("Quantity", document);
            }
        }

        Shape(
            "LookupArticle",
            ["id", "name", "vendor", "isActive", "eans", "mainEan", "sellingPrice", "stockTotal", "customerDiscountEligible", "isCommission"],
            ("stockTotal", "Quantity"),
            ("stockAtLocation", "Quantity"));
        // The movements of an article (feature 005, C8): every property is required, the change is a Quantity.
        Shape("ArticleMovementRow", ["movement", "finalizedAt", "reason", "location", "change", "count"], ("change", "Quantity"));
        // Set for a commission article only (feature 017).
        if (schemas.TryGetValue("ArticleMovementRow", out var rowSchema) && rowSchema is OpenApiSchema { Properties: { } rowProperties })
        {
            rowProperties["count"] = NullableQuantity();
        }
        Shape("ArticleMovementPage", ["items", "page", "pageSize", "pageCount", "matchCount"]);
        Shape(
            "ArticleLookupResult",
            ["kind"],
            ("match", "LookupArticle"),
            ("otherVendor", "LookupArticle"));

        if (!schemas.ContainsKey("ProblemDetails"))
        {
            return;
        }

        // Refusals of a movement write that are not field errors (contract: MovementRefusal).
        schemas["MovementRefusal"] = new OpenApiSchema
        {
            AllOf =
            [
                new OpenApiSchemaReference("ProblemDetails", document),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string> { "code" },
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["code"] = EnumSchema(["notDraft", "notFinalized", "notRevertable", "alreadyReverted", "noLines", "incomplete", "zeroQuantity", "articleDeleted", "locationInactive", "stockChanged", "insufficientStock", "directionNotAllowed", "vendorMismatch", "headerLocked", "articleInactive"]),
                        ["fields"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } },
                        ["lineIds"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" } },
                        ["locationIds"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" } },
                        ["direction"] = new OpenApiSchemaReference("CorrectionDirection", document),
                        ["movement"] = new OpenApiSchemaReference("MovementRef", document),
                        ["lines"] = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Array,
                            Items = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Required = new HashSet<string> { "lineId" },
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    ["lineId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                                    ["articleId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                                    ["locationId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                                    ["baseStock"] = new OpenApiSchemaReference("Quantity", document),
                                    ["currentStock"] = new OpenApiSchemaReference("Quantity", document),
                                    ["available"] = new OpenApiSchemaReference("Quantity", document),
                                },
                            },
                        },
                    },
                },
            ],
        };

        // Writes that can be refused for stored state answer 409 with a field error or a MovementRefusal.
        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
        {
            if (operation.OperationId is "saveStockMovement" or "discardStockMovement" or "finalizeStockMovement"
                && operation.Responses?.TryGetValue("409", out var conflict) == true && conflict is OpenApiResponse conflictResponse)
            {
                conflictResponse.Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new()
                    {
                        Schema = new OpenApiSchema
                        {
                            OneOf = [new OpenApiSchemaReference("ValidationProblemDetails", document), new OpenApiSchemaReference("MovementRefusal", document)],
                        },
                    },
                };
            }
        }
    }
}
