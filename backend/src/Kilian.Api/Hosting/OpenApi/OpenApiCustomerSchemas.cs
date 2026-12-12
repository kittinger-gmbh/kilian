using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    /// <summary>
    /// Customers (feature 015): the refusal of a customer rule (<c>CustomerRefusal</c>, on 404 and 409 of the operations that declare it), the
    /// create body with the optional card number (<c>CustomerCreateInput</c>), the sale amendments (<c>LineDiscountSource</c>,
    /// <c>SaleCustomerInput</c>, <c>SaleValidationCode</c>, ...), and the bodies the binder reads by hand, whose records carry members
    /// the contract does not list.
    /// </summary>
    private static void ShapeCustomerSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        OpenApiSchemaReference Ref(string name) => new(name, document);
        static OpenApiSchema NullableString(int? maxLength = null, string? pattern = null) =>
            new() { Type = JsonSchemaType.String | JsonSchemaType.Null, MaxLength = maxLength, Pattern = pattern };

        // Bodies read by hand: the contract lists only the real members; only the names are required.
        schemas["CustomerInput"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "firstName", "lastName" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["firstName"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 100 },
                ["lastName"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 100 },
                ["street"] = NullableString(150),
                ["houseNumber"] = NullableString(30),
                ["plz"] = NullableString(pattern: "^[1-9][0-9]{3}$"),
                ["place"] = NullableString(100),
                ["email"] = NullableString(254),
                ["phone"] = NullableString(40),
                ["discountLevelId"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = "uuid" },
            },
        };
        schemas["CustomerCreateInput"] = new OpenApiSchema
        {
            AllOf =
            [
                Ref("CustomerInput"),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["cardNumber"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Description = "Pre-printed card; spaces and hyphens ignored; absent or null: generate" },
                    },
                },
            ],
        };
        schemas["CustomerCardInput"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["cardNumber"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Description = "Absent or null: generate" },
            },
        };
        if (schemas.TryGetValue("DuplicateQuery", out var duplicateQuery) && duplicateQuery is OpenApiSchema duplicateSchema)
        {
            duplicateSchema.Required = null;
        }

        schemas["CustomerRefusal"] = new OpenApiSchema
        {
            AllOf =
            [
                Ref("ProblemDetails"),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string> { "code" },
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["code"] = EnumSchema([
                            "unknownCard", "customerNotFound", "customerInactive", "customerAnonymised", "customerHasSales", "customerHasNoSales",
                            "customerRangeExhausted", "cardNumberTaken", "discountLevelInUse", "printerNotFound", "notLabelPrinter",
                            "printerUnavailable", "jobIdReused",
                        ]),
                        ["customerCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                        ["displayName"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Only with customerInactive from lookupCustomerCard (409)" },
                    },
                },
            ],
        };

        // Feature 015 amendments of the sale (contract: LineDiscountSource, SaleLineCustomerFields, SaleValidationCode, ...).
        schemas["LineDiscountSource"] = EnumSchema(["entered", "customer"]);
        schemas["LineDiscountSourceStored"] = EnumSchema(["none", "entered", "customer"]);
        schemas["SaleValidationCode"] = EnumSchema(["lineDiscount.ambiguous", "lineDiscountPercent.outOfRange", "lineDiscountPercent.tooManyDecimals", "lineDiscount.noCustomer"]);
        var percent = () => new OpenApiSchema { Type = JsonSchemaType.Number | JsonSchemaType.Null, Format = "double" };
        schemas["SaleLineInputCustomerFields"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["lineDiscountPercent"] = percent(),
                ["lineDiscountSource"] = Ref("LineDiscountSource"),
                ["customerDiscountEligible"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
            },
        };
        schemas["SaleLineCustomerFields"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "lineDiscountSource", "customerDiscountEligible" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["lineDiscountPercent"] = percent(),
                ["lineDiscountSource"] = Ref("LineDiscountSourceStored"),
                ["customerDiscountEligible"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
            },
        };
        schemas["SaleCustomerRefusal"] = new OpenApiSchema
        {
            AllOf =
            [
                Ref("ProblemDetails"),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string> { "code" },
                    Properties = new Dictionary<string, IOpenApiSchema> { ["code"] = EnumSchema(["customerNotFound", "customerInactive"]) },
                },
            ],
        };
        schemas["SaleCustomerInput"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "id", "discountPercent", "discountLevelName" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                ["discountPercent"] = new OpenApiSchema { Type = JsonSchemaType.Number, Format = "double" },
                ["discountLevelName"] = NullableString(),
            },
        };
        if (schemas.TryGetValue("SaleInput", out var saleInput) && saleInput is OpenApiSchema { Properties: { } saleProperties })
        {
            saleProperties["customer"] = new OpenApiSchema
            {
                OneOf = [Ref("SaleCustomerInput"), new OpenApiSchema { Type = JsonSchemaType.Null }],
            };
        }

        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
        {
            var refusal = new Dictionary<string, OpenApiMediaType>
            {
                ["application/problem+json"] = new() { Schema = Ref("CustomerRefusal") },
            };
            switch (operation.OperationId)
            {
                case "createCustomer":
                    operation.RequestBody = new OpenApiRequestBody
                    {
                        Required = true,
                        Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = Ref("CustomerCreateInput") } },
                    };
                    break;
                case "lookupCustomerCard" or "printCustomerCardLabels":
                    SetContent(operation, "404", refusal);
                    break;
            }

            if (operation.OperationId is "lookupCustomerCard" or "createCustomer" or "updateCustomer" or "deleteCustomer" or "setCustomerActive"
                or "anonymiseCustomer" or "replaceCustomerCard" or "printCustomerCardLabels" or "deleteDiscountLevel")
            {
                SetContent(operation, "409", refusal);
            }
        }

        static void SetContent(OpenApiOperation operation, string status, Dictionary<string, OpenApiMediaType> content)
        {
            if (operation.Responses?.TryGetValue(status, out var response) == true && response is OpenApiResponse concrete)
            {
                concrete.Content = new Dictionary<string, OpenApiMediaType>(content);
            }
        }
    }
}
