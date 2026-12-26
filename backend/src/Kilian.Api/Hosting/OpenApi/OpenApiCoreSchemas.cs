using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    private static Task ApplyRolePermissionSchemas(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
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
    }

    private static Task ApplyCoreSchemas(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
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

        // fixedKind is a nullable string in the record; the contract names the FixedKind enum (with null) and requires the property.
        schemas["FixedKind"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String | JsonSchemaType.Null,
            Enum = [JsonValue.Create("purchase"), JsonValue.Create("sale"), JsonValue.Create("transfer"), JsonValue.Create("reversal"), JsonValue.Create("inventory"), null!],
        };
        foreach (var reasonName in new[] { "MovementReason", "MovementReasonDetails" })
        {
            if (schemas.TryGetValue(reasonName, out var reasonSchema) && reasonSchema is OpenApiSchema reasonOpenApi)
            {
                reasonOpenApi.Required ??= new HashSet<string>();
                reasonOpenApi.Required.Add("fixedKind");
                reasonOpenApi.Required.Add("correctionDirection");
                if (reasonOpenApi.Properties is { } reasonProperties)
                {
                    reasonProperties["fixedKind"] = new OpenApiSchemaReference("FixedKind", document);
                    reasonProperties["correctionDirection"] = new OpenApiSchemaReference("CorrectionDirection", document);
                }
            }
        }

        // Reasons: which stock changes a correction may book. The input is read by hand, so its properties are nullable.
        schemas["CorrectionDirection"] = EnumSchema(["both", "increase", "decrease"]);
        if (schemas.TryGetValue("MovementReasonInput", out var reasonInput) && reasonInput is OpenApiSchema reasonInputSchema)
        {
            reasonInputSchema.Required = new HashSet<string> { "name" };
            if (reasonInputSchema.Properties is { } inputProperties)
            {
                inputProperties["correctionDirection"] = new OpenApiSchemaReference("CorrectionDirection", document);
            }
        }

        // NameInput is read by hand, so its name is nullable in the record; the contract requires it.
        if (schemas.TryGetValue("NameInput", out var nameInput) && nameInput is OpenApiSchema nameInputSchema)
        {
            nameInputSchema.Required = new HashSet<string> { "name" };
        }

        if (schemas.TryGetValue("TaxRateInput", out var taxRateInput) && taxRateInput is OpenApiSchema taxRateInputSchema)
        {
            taxRateInputSchema.Required = new HashSet<string> { "percentage" };
            taxRateInputSchema.Properties ??= new Dictionary<string, IOpenApiSchema>();
            taxRateInputSchema.Properties["rksvCategory"] = NullableRef("RksvCategory", document);
        }

        // Feature 012: the RKSV category of a tax rate, nullable on the rate and on the input (read by hand, so the input is lenient).
        schemas["RksvCategory"] = EnumSchema(["normal", "reduced1", "reduced2", "zero", "special"]);
        if (schemas.TryGetValue("TaxRate", out var taxRate) && taxRate is OpenApiSchema taxRateSchema && taxRateSchema.Properties is { } taxRateProperties)
        {
            taxRateProperties["rksvCategory"] = NullableRef("RksvCategory", document);
        }

        if (schemas.TryGetValue("TaxRateDetails", out var taxRateDetails) && taxRateDetails is OpenApiSchema taxRateDetailsSchema && taxRateDetailsSchema.Properties is { } taxRateDetailsProperties)
        {
            taxRateDetailsProperties["rksvCategory"] = NullableRef("RksvCategory", document);
        }

        // Both account inputs are read by hand with nullable properties; the contract requires them and types the number as integer.
        if (schemas.TryGetValue("ProceedsAccountInput", out var accountInput) && accountInput is OpenApiSchema accountInputSchema)
        {
            accountInputSchema.Required = new HashSet<string> { "accountNumber", "name" };
            if (accountInputSchema.Properties?.TryGetValue("accountNumber", out var accountNumber) == true && accountNumber is OpenApiSchema numberSchema)
            {
                numberSchema.Type = JsonSchemaType.Integer;
                numberSchema.Format = null;
            }
        }

        if (schemas.TryGetValue("RegisterInput", out var registerInput) && registerInput is OpenApiSchema registerInputSchema)
        {
            registerInputSchema.Required = new HashSet<string> { "name", "locationId", "accountId" };
        }

        if (schemas.TryGetValue("ProceedsAccountUpdateInput", out var accountUpdateInput) && accountUpdateInput is OpenApiSchema accountUpdateSchema)
        {
            accountUpdateSchema.Required = new HashSet<string> { "name" };
        }

        if (schemas.TryGetValue("CategoryInput", out var categoryInput) && categoryInput is OpenApiSchema categoryInputSchema)
        {
            categoryInputSchema.Required = new HashSet<string> { "name", "proceedsAccountId" };
        }

        if (schemas.TryGetValue("CategoryUpdateInput", out var categoryUpdateInput) && categoryUpdateInput is OpenApiSchema categoryUpdateSchema)
        {
            categoryUpdateSchema.Required = new HashSet<string> { "name", "proceedsAccountId" };
        }

        // Refusals that are not field errors (inUse, reactivationBlocked): a ProblemDetails with a code (contract: MasterDataRefusal).
        if (schemas.ContainsKey("ProblemDetails"))
        {
            schemas["MasterDataRefusal"] = new OpenApiSchema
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
                            ["code"] = EnumSchema(["inUse", "reactivationBlocked", "hasArticles", "hasStock", "fixedReason", "hasStockMovements", "hasInventoryRuns", "usedByRegisters", "hasRegisterTransactions", "dayOpen", "accountLocked", "locationInactive", "builtInCategory"]),
                            ["names"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } },
                            ["count"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                            ["blockedBy"] = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Required = new HashSet<string> { "type", "id" },
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    ["type"] = EnumSchema(["taxRate", "proceedsAccount"]),
                                    ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                                    ["percentage"] = new OpenApiSchema { Type = JsonSchemaType.Number },
                                    ["accountNumber"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                                    ["name"] = new OpenApiSchema { Type = JsonSchemaType.String },
                                },
                            },
                        },
                    },
                ],
            };

            // Delete and active operations refuse with a MasterDataRefusal on 409.
            foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
            {
                if (operation.OperationId is "deleteTaxRate" or "deleteProceedsAccount" or "setProceedsAccountActive" or "deleteCategory" or "deleteVendor"
                        or "deleteStockLocation" or "setStockLocationActive" or "deleteMovementReason" or "setMovementReasonActive"
                        or "deleteRegister" or "setRegisterActive"
                    && operation.Responses?.TryGetValue("409", out var conflict) == true && conflict is OpenApiResponse conflictResponse)
                {
                    conflictResponse.Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference("MasterDataRefusal", document) },
                    };
                }
            }
        }

        // A missing generateCustomEan means false (the C# record has no default, the contract does); a missing manufacturerNumber means none.
        if (schemas.TryGetValue("ArticleInput", out var articleInput) && articleInput is OpenApiSchema { Required: { } articleRequired })
        {
            articleRequired.Remove("generateCustomEan");
            articleRequired.Remove("manufacturerNumber");
            articleRequired.Remove("valuation");
        }

        // Refusals of an article write that are not field errors (contract: ArticleRefusal).
        if (schemas.ContainsKey("ProblemDetails"))
        {
            schemas["ArticleRefusal"] = new OpenApiSchema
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
                            ["code"] = EnumSchema(["eanAssigned", "manufacturerNumberAssigned", "customRangeExhausted", "hasStock", "hasStockMovements", "hasInventoryEntries"]),
                            ["count"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                            ["stockTotal"] = new OpenApiSchemaReference("Quantity", document),
                            ["ean"] = new OpenApiSchema { Type = JsonSchemaType.String },
                            ["manufacturerNumber"] = new OpenApiSchema { Type = JsonSchemaType.String },
                            ["article"] = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Required = new HashSet<string> { "id", "name" },
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                                    ["name"] = new OpenApiSchema { Type = JsonSchemaType.String },
                                },
                            },
                        },
                    },
                ],
            };

            // Creating an article is refused with a field error or an ArticleRefusal on 409.
            foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
            {
                if (operation.OperationId is "createArticle"
                    && operation.Responses?.TryGetValue("409", out var conflict) == true && conflict is OpenApiResponse conflictResponse)
                {
                    conflictResponse.Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/problem+json"] = new()
                        {
                            Schema = new OpenApiSchema
                            {
                                OneOf = [new OpenApiSchemaReference("ValidationProblemDetails", document), new OpenApiSchemaReference("ArticleRefusal", document)],
                            },
                        },
                    };
                }
            }
        }

        if (schemas.TryGetValue("ActiveInput", out var sharedActiveInput) && sharedActiveInput is OpenApiSchema sharedActiveInputSchema)
        {
            sharedActiveInputSchema.Required = new HashSet<string> { "isActive" };
        }

        if (schemas.TryGetValue("VendorActiveInput", out var activeInput) && activeInput is OpenApiSchema activeInputSchema)
        {
            activeInputSchema.Required = new HashSet<string> { "isActive" };
        }

        // Deleting an article is refused with an ArticleRefusal on 409 (hasStockMovements, contract: ArticleRefusal).
        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
        {
            if (operation.OperationId is "deleteArticle" or "setArticleActive"
                && operation.Responses?.TryGetValue("409", out var conflict) == true && conflict is OpenApiResponse conflictResponse)
            {
                conflictResponse.Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference("ArticleRefusal", document) },
                };
            }
        }

        // Inventory runs: the status is a name (contract: InventoryStatus), the value is money (contract: Money), and the refusals
        // of a run write are 409 problems with a code (contract: InventoryRefusal). The run's preview of a booking (T069) is not
        // defined yet, so InventoryRefusal has no preview member here.
        schemas["InventoryStatus"] = EnumSchema(["open", "closed", "booked"]);
        schemas["Money"] = new OpenApiSchema { Type = JsonSchemaType.Number };
        foreach (var runSchemaName in new[] { "InventoryRun", "InventoryRunDetails" })
        {
            if (schemas.TryGetValue(runSchemaName, out var runSchema) && runSchema is OpenApiSchema { Properties: { } runProperties })
            {
                runProperties["status"] = new OpenApiSchemaReference("InventoryStatus", document);
                runProperties["inventoryValue"] = new OpenApiSchemaReference("Money", document);
            }
        }

        // The booking preview (contract: BookingPreview): the value change is money, the lowest stock a Quantity.
        if (schemas.TryGetValue("BookingPreview", out var bookingPreview) && bookingPreview is OpenApiSchema { Properties: { } previewProperties })
        {
            previewProperties["valueChange"] = new OpenApiSchemaReference("Money", document);
        }

        if (schemas.TryGetValue("BookingPreviewNegativeStock", out var negativeStock) && negativeStock is OpenApiSchema { Properties: { } negativeProperties })
        {
            negativeProperties["lowestStock"] = new OpenApiSchemaReference("Quantity", document);
        }

        // Inventory entries (feature 007, US2): the valuation and the buying price are money, the quantity is a Quantity (contract).
        foreach (var entrySchemaName in new[] { "InventoryEntry", "InventoryEntrySaved" })
        {
            if (schemas.TryGetValue(entrySchemaName, out var entrySchema) && entrySchema is OpenApiSchema { Properties: { } inventoryEntryProperties })
            {
                inventoryEntryProperties["buyingPrice"] = new OpenApiSchemaReference("Money", document);
                inventoryEntryProperties["valuation"] = new OpenApiSchemaReference("Money", document);
                inventoryEntryProperties["quantity"] = new OpenApiSchemaReference("Quantity", document);
            }
        }

        if (schemas.TryGetValue("InventoryArticle", out var inventoryArticle) && inventoryArticle is OpenApiSchema { Properties: { } articleProperties })
        {
            foreach (var moneyName in new[] { "buyingPrice", "sellingPrice", "defaultValuation" })
            {
                articleProperties[moneyName] = new OpenApiSchemaReference("Money", document);
            }

            articleProperties["valueBasis"] = new OpenApiSchemaReference("ValueBasis", document);
        }

        // Accounts and registers (feature 010): the kind and the day status are named enums, the cash balance is money, and the
        // open day is absent (not required) while no day is open.
        schemas["AccountKind"] = EnumSchema(["asset", "clearing", "proceeds"]);
        schemas["DayStatus"] = EnumSchema(["none", "open", "closed", "closingMissing"]);
        foreach (var accountSchemaName in new[] { "AccountRef", "ProceedsAccount", "ProceedsAccountDetails" })
        {
            if (schemas.TryGetValue(accountSchemaName, out var accountSchema) && accountSchema is OpenApiSchema { Properties: { } accountProperties })
            {
                accountProperties["kind"] = new OpenApiSchemaReference("AccountKind", document);
            }
        }

        foreach (var registerSchemaName in new[] { "Register", "RegisterDetails" })
        {
            if (schemas.TryGetValue(registerSchemaName, out var registerSchema) && registerSchema is OpenApiSchema { Properties: { } registerProperties })
            {
                registerProperties["balance"] = new OpenApiSchemaReference("Money", document);
                registerProperties["dayStatus"] = new OpenApiSchemaReference("DayStatus", document);
                registerSchema.Required?.Remove("openDayDate");
                registerSchema.Required?.Remove("openedAt");
            }
        }

        // The body of createInventoryEntry (contract: InventoryEntryInput, InventoryEntryCreate = Input + id and articleId).
        schemas["InventoryEntryInput"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "quantity", "valuation" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["quantity"] = new OpenApiSchemaReference("Quantity", document),
                ["valuation"] = new OpenApiSchemaReference("Money", document),
                ["rememberValuation"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
                ["articleEtag"] = new OpenApiSchema { Type = JsonSchemaType.String },
            },
        };
        schemas["InventoryEntryCreate"] = new OpenApiSchema
        {
            AllOf =
            [
                new OpenApiSchemaReference("InventoryEntryInput", document),
                new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string> { "id", "articleId" },
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                        ["articleId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                    },
                },
            ],
        };

        if (schemas.ContainsKey("ProblemDetails") && schemas.ContainsKey("InventoryRunRef"))
        {
            schemas["InventoryRefusal"] = new OpenApiSchema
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
                            ["code"] = EnumSchema(["runExists", "dateNotAfterBooked", "locked", "booked", "hasEntries", "notOpen", "notClosed", "tooEarly", "bookingChanged", "noArticle", "invalidEan"]),
                            ["run"] = new OpenApiSchemaReference("InventoryRunRef", document),
                            ["lastBookedDate"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date" },
                            ["fields"] = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Array,
                                Items = EnumSchema(["locationId", "inventoryDate"]),
                            },
                            ["count"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                            ["closableFrom"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date" },
                            ["preview"] = new OpenApiSchemaReference("BookingPreview", document),
                            ["ean"] = new OpenApiSchema { Type = JsonSchemaType.String },
                            ["input"] = new OpenApiSchema { Type = JsonSchemaType.String },
                        },
                    },
                ],
            };

            // Refusals of a run write: a field error (ValidationProblemDetails) or an InventoryRefusal, both on 409.
            foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
            {
                if (operation.OperationId is "createInventoryRun" or "updateInventoryRun" or "deleteInventoryRun" or "closeInventoryRun" or "reopenInventoryRun" or "bookInventoryRun" or "scanInventoryEntry"
                        or "updateInventoryEntry" or "deleteInventoryEntry"
                    && operation.Responses?.TryGetValue("409", out var conflict) == true && conflict is OpenApiResponse conflictResponse)
                {
                    conflictResponse.Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/problem+json"] = new()
                        {
                            Schema = new OpenApiSchema
                            {
                                OneOf = [new OpenApiSchemaReference("ValidationProblemDetails", document), new OpenApiSchemaReference("InventoryRefusal", document)],
                            },
                        },
                    };
                }
            }

            // A stale entry is refused with the entry (or, for a stale "Bewertung merken", the article) as body (contract: EntryPreconditionFailed).
            foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
            {
                if (operation.OperationId is "updateInventoryEntry" or "deleteInventoryEntry"
                    && operation.Responses?.TryGetValue("412", out var precondition) == true && precondition is OpenApiResponse preconditionResponse)
                {
                    preconditionResponse.Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/json"] = new()
                        {
                            Schema = new OpenApiSchema
                            {
                                OneOf = [new OpenApiSchemaReference("InventoryEntry", document), new OpenApiSchemaReference("InventoryArticle", document)],
                            },
                        },
                    };
                }
            }

            // An EAN the scan cannot use is an InventoryRefusal on 422 (contract: LookupMiss); nothing is saved.
            foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
            {
                if (operation.OperationId is "scanInventoryEntry" or "lookupInventoryArticle"
                    && operation.Responses?.TryGetValue("422", out var unprocessable) == true && unprocessable is OpenApiResponse unprocessableResponse)
                {
                    unprocessableResponse.Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference("InventoryRefusal", document) },
                    };
                }
            }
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

        if (schemas.TryGetValue("HistoryEntry", out var historyEntry) && historyEntry.Properties is { } entryProperties)
        {
            entryProperties["id"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int64" };

            // causedBy is omitted (not null) when absent: the contract makes it optional.
            ((OpenApiSchema)historyEntry).Required?.Remove("causedBy");
            if (entryProperties.ContainsKey("causedBy"))
            {
                entryProperties["causedBy"] = new OpenApiSchemaReference("CausedBy", document);
            }
        }

        if (schemas.TryGetValue("HistoryEvent", out var historyEvent))
        {
            ((OpenApiSchema)historyEvent).Type = JsonSchemaType.String;
        }

        // Only referenced by the (removed) generic property types of HistoryChange.
        schemas.Remove("JsonNode");

        if (schemas.TryGetValue("HistoryChange", out var historyChange) && historyChange.Properties is { } changeProperties)
        {
            changeProperties["field"] = EnumSchema(
            ["name", "calculationFactor", "isActive", "percentage", "accountNumber", "taxRate", "parent", "proceedsAccount", "mainEan"]);
            var any = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Number | JsonSchemaType.Boolean | JsonSchemaType.Object | JsonSchemaType.Null };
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
    }
}
