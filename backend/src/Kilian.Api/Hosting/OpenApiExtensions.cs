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

                if (type.Type == typeof(TaxRates.TaxRateResponse))
                {
                    return "TaxRate";
                }

                if (type.Type == typeof(ProceedsAccounts.ProceedsAccountResponse))
                {
                    return "ProceedsAccount";
                }

                if (type.Type == typeof(Categories.CategoryResponse))
                {
                    return "Category";
                }

                if (type.Type == typeof(Articles.ArticleEanResponse))
                {
                    return "ArticleEan";
                }

                if (type.Type == typeof(Articles.ArticleResponse))
                {
                    return "Article";
                }

                if (type.Type == typeof(StockLocations.StockLocationResponse))
                {
                    return "StockLocation";
                }

                if (type.Type == typeof(Registers.RegisterResponse))
                {
                    return "Register";
                }

                if (type.Type == typeof(ProceedsAccounts.ProceedsAccountRef))
                {
                    return "AccountRef";
                }

                if (type.Type == typeof(MovementReasons.MovementReasonResponse))
                {
                    return "MovementReason";
                }

                if (type.Type == typeof(Stock.MovementResponse))
                {
                    return "StockMovement";
                }

                if (type.Type == typeof(Stock.MovementLineResponse))
                {
                    return "StockMovementLine";
                }

                if (type.Type == typeof(Inventory.InventoryRunResponse))
                {
                    return "InventoryRun";
                }

                if (type.Type == typeof(Inventory.InventoryEntryResponse))
                {
                    return "InventoryEntry";
                }

                if (type.Type == typeof(Inventory.InventoryArticleResponse))
                {
                    return "InventoryArticle";
                }

                if (type.Type == typeof(Inventory.InventoryEntrySavedResponse))
                {
                    return "InventoryEntrySaved";
                }

                if (type.Type == typeof(Inventory.InventoryEntryPageResponse))
                {
                    return "InventoryEntryPage";
                }

                if (type.Type == typeof(Inventory.EvaluationRowResponse))
                {
                    return "EvaluationRow";
                }

                if (type.Type == typeof(Inventory.EvaluationValuationResponse))
                {
                    return "EvaluationValuation";
                }

                if (type.Type == typeof(Inventory.InventoryEvaluationResponse))
                {
                    return "InventoryEvaluation";
                }

                if (type.Type == typeof(Inventory.BookingPreviewResponse))
                {
                    return "BookingPreview";
                }

                if (type.Type == typeof(Inventory.RevaluationPreviewResponse))
                {
                    return "RevaluationPreview";
                }

                // Point of sale (feature 010): the contract's names of the sale, tax and overview schemas.
                if (type.Type == typeof(Pos.SaleLineResponse))
                {
                    return "SaleLine";
                }

                if (type.Type == typeof(Pos.TaxTotalResponse))
                {
                    return "TaxTotal";
                }

                if (type.Type == typeof(Pos.RegisterTransactionSummary))
                {
                    return "RegisterTransaction";
                }

                if (type.Type == typeof(Pos.DayFiguresResponse))
                {
                    return "DayFigures";
                }

                if (type.Type == typeof(Pos.RegisterOverviewResponse))
                {
                    return "RegisterOverview";
                }

                if (type.Type == typeof(Pos.DayClosingResponse))
                {
                    return "DayClosing";
                }

                if (type.Type == typeof(Pos.DayClosingPageResponse))
                {
                    return "DayClosingPage";
                }

                // The API names differ from the entity and helper types behind them.
                if (type.Type == typeof(History.HistoryEntryResponse))
                {
                    return "HistoryEntry";
                }

                if (type.Type == typeof(CardTerminals.CardTerminalResponse))
                {
                    return "CardTerminal";
                }

                if (type.Type == typeof(CardTerminals.CardTerminalDetailsResponse))
                {
                    return "CardTerminalDetails";
                }

                if (type.Type == typeof(CardTerminals.CardTerminalSummaryResponse))
                {
                    return "CardTerminalSummary";
                }

                if (type.Type == typeof(CardTerminals.MenuLockResponse))
                {
                    return "MenuLock";
                }

                if (type.Type == typeof(CardTerminals.CardTerminalPinResponse))
                {
                    return "CardTerminalPin";
                }

                if (type.Type == typeof(CardTerminals.CardTerminalInput))
                {
                    return "CardTerminalInput";
                }

                if (type.Type == typeof(CardTerminals.CardTerminalRefusalBody))
                {
                    return "CardTerminalRefusal";
                }

                if (type.Type == typeof(Pos.CardPaymentResponse))
                {
                    return "CardPayment";
                }

                // Feature 013: one card part of the day figures (DayFigures.cardPayments).
                if (type.Type == typeof(Pos.CardPaymentFigure))
                {
                    return "DayCardPayment";
                }

                if (type.Type == typeof(Pos.CardPartResponse))
                {
                    return "CardPart";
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
                                    ["code"] = EnumSchema(["inUse", "reactivationBlocked", "hasArticles", "hasStock", "fixedReason", "hasStockMovements", "hasInventoryRuns", "usedByRegisters", "hasRegisterTransactions", "dayOpen", "accountLocked", "locationInactive"]),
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
                schemas["AccountKind"] = EnumSchema(["asset", "proceeds"]);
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
            });
            options.AddDocumentTransformer((document, _, _) =>
            {
                ShapeStockSchemas(document);
                ShapeLabelSchemas(document);
                ShapePosSchemas(document);
                ShapeCustomerSchemas(document);
                ShapePrinterSchemas(document);
                ShapeCardTerminalSchemas(document);
                ShapeCardPaymentSchemas(document);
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
            });
        });
        return services;
    }

    /// <summary>
    /// Label printing schemas (feature 006): the refusal of a print (<c>LabelPrintRefusal</c>) on 404 and 409, the job document the
    /// connector fetches (a gzip body the generator cannot see), and the required properties of the hand-read connector result.
    /// </summary>
    private static void ShapeLabelSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        if (schemas.TryGetValue("ConnectorJobResult", out var result) && result is OpenApiSchema resultSchema)
        {
            resultSchema.Required = new HashSet<string> { "outcome" };
            resultSchema.Properties!["outcome"] = EnumSchema(["sent", "failed"]);
            resultSchema.Properties["reason"] = EnumSchema(["printerOffline", "printerPaused", "paperOut", "printerError"]);
        }

        // The reason is only present with "failed" (it is omitted from the JSON otherwise).
        if (schemas.TryGetValue("LabelPrintResult", out var printResult) && printResult is OpenApiSchema printResultSchema)
        {
            printResultSchema.Required?.Remove("reason");
        }

        schemas["LabelJobDocument"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "format", "labels" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["format"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string> { "widthMm", "heightMm", "dpi" },
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["widthMm"] = new OpenApiSchema { Type = JsonSchemaType.Number },
                        ["heightMm"] = new OpenApiSchema { Type = JsonSchemaType.Number },
                        ["dpi"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                    },
                },
                ["labels"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { "copies", "image" },
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["copies"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                            ["image"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Binary PBM (P4), 300 x 300 px, 1 = black; base64" },
                        },
                    },
                },
            },
        };

        if (!schemas.ContainsKey("ProblemDetails"))
        {
            return;
        }

        schemas["LabelPrintRefusal"] = new OpenApiSchema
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
                        ["code"] = EnumSchema(["articleNotFound", "noEan", "priceTooHigh", "jobIdReused", "printerNotFound", "notLabelPrinter", "printerUnavailable"]),
                        ["articleId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                        ["printerStatus"] = new OpenApiSchemaReference("PrinterStatus", document),
                    },
                },
            ],
        };

        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
        {
            if (operation.OperationId == "createLabelPrint")
            {
                foreach (var status in new[] { "404", "409" })
                {
                    if (operation.Responses?.TryGetValue(status, out var refusal) == true && refusal is OpenApiResponse refusalResponse)
                    {
                        refusalResponse.Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference("LabelPrintRefusal", document) },
                        };
                    }
                }
            }
            else if (operation.OperationId == "fetchLabelJob"
                && operation.Responses?.TryGetValue("200", out var fetched) == true && fetched is OpenApiResponse fetchedResponse)
            {
                fetchedResponse.Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new() { Schema = new OpenApiSchemaReference("LabelJobDocument", document) },
                };
            }
        }
    }

    /// <summary>
    /// Stock movement schemas (contract: stock-movements). The generator emits plain strings and numbers for the enums and quantities,
    /// nullable references as <c>oneOf</c>, and requires every non-nullable property; the contract names <c>MovementType</c>,
    /// <c>MovementStatus</c> and <c>Quantity</c>, references optional objects directly and lists its own required properties.
    /// </summary>
    /// <summary>
    /// The point of sale (feature 010): the 409 refusal of a sale is a <c>PosRefusal</c> (contract). Its members follow the contract;
    /// <c>overview</c> is added with the closing endpoints that return <c>RegisterOverview</c>.
    /// </summary>
    private static void ShapePosSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        // The sale request: the discount is optional (null = none) and so is the payment's given amount.
        schemas["DiscountInput"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "kind", "value" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["kind"] = EnumSchema(["amount", "percent"]),
                ["value"] = new OpenApiSchema { Type = JsonSchemaType.Number, Format = "double" },
            },
        };
        if (schemas.TryGetValue("SaleInput", out var saleInput) && saleInput is OpenApiSchema sale)
        {
            sale.Required = new HashSet<string> { "id", "lines", "paymentMethod" };
            sale.Properties ??= new Dictionary<string, IOpenApiSchema>();
            sale.Properties["discount"] = new OpenApiSchema
            {
                OneOf = [new OpenApiSchemaReference("DiscountInput", document), new OpenApiSchema { Type = JsonSchemaType.Null }],
            };
        }

        // The register transaction of a movement is null for every movement but a sale (contract: RegisterTransactionLink | null).
        foreach (var name in new[] { "StockMovement", "StockMovementListItem" })
        {
            if (schemas.TryGetValue(name, out var movement) && movement is OpenApiSchema { Properties: not null } movementSchema
                && movementSchema.Properties.ContainsKey("registerTransaction"))
            {
                movementSchema.Properties["registerTransaction"] = new OpenApiSchema
                {
                    OneOf = [new OpenApiSchemaReference("RegisterTransactionLink", document), new OpenApiSchema { Type = JsonSchemaType.Null }],
                };
            }
        }

        schemas["PosRefusal"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "code" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["code"] = EnumSchema([
                    "registerInactive", "dayClosed", "dayNotClosed", "noOpenDay", "articleInactive", "articleDeleted", "insufficientCash",
                    "alreadyCancelled", "isCancellation", "notASale", "locationInactive", "countMismatch", "lastNumberChanged", "notReopenable",
                    "idConflict", "noCardTerminal", "terminalInactive", "menuLockInactive", "menuLockUnavailable", "terminalOffline", "terminalBusy", "cardPaymentRunning",
                    "noCardPayment", "serviceUnavailable", "configuration", "abortNotPossible", "notUnclear", "cardRefundFailed",
                ]),
                ["detail"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["code"] = EnumSchema(["refundNotAllowed", "notRefundable", "serviceUnavailable"]),
                    },
                },
                ["date"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date", Description = "dayNotClosed" },
                ["article"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                        ["name"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    },
                },
                ["available"] = new OpenApiSchemaReference("Money", document),
                ["expected"] = new OpenApiSchemaReference("Money", document),
                ["counted"] = new OpenApiSchemaReference("Money", document),
                ["difference"] = new OpenApiSchemaReference("Money", document),
                ["cancellation"] = new OpenApiSchemaReference("TransactionRef", document),
                ["location"] = new OpenApiSchema { Type = JsonSchemaType.String },
            },
        };

        // The overview's refusal carries the current overview (contract: PosRefusal.overview) when a closing is refused (lastNumberChanged).
        schemas["PosRefusal"].Properties!["overview"] = new OpenApiSchemaReference("RegisterOverview", document);

        ShapeSaleAndDaySchemas(document, schemas);

        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
        {
            if (operation.OperationId is "recordSale" or "closeDay" or "reopenDay" or "cancelSale" or "recordCashMovement" or "startCardPayment" or "abortCardPayment" or "resolveCardPayment"
                && operation.Responses?.TryGetValue("409", out var conflict) == true && conflict is OpenApiResponse conflictResponse)
            {
                conflictResponse.Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference("PosRefusal", document) },
                };
            }
        }
    }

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

    /// <summary>
    /// The sale input and output and the register's day schemas (contract: SaleLineInput, SaleCount, SaleLine, TaxTotal, TransactionKind,
    /// RegisterTransaction, RegisterTransactionDetails, DayFigures, RegisterOverview). The generator emits plain strings and numbers, inlines
    /// the basket lines and requires every property; the contract names the money and count types and lists its own required members.
    /// </summary>
    private static void ShapeSaleAndDaySchemas(OpenApiDocument document, IDictionary<string, IOpenApiSchema> schemas)
    {
        OpenApiSchemaReference Ref(string name) => new(name, document);

        schemas["SaleCount"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Number,
            Description = "Not 0; negative = return line. One decimal, −999.9 to 999.9.",
        };
        schemas["TransactionKind"] = EnumSchema(["sale", "cancellation", "deposit", "withdrawal"]);

        schemas["SaleLineInput"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "articleId", "count", "unitPrice" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["articleId"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                ["count"] = Ref("SaleCount"),
                ["unitPrice"] = Ref("Money"),
                ["lineDiscount"] = Ref("Money"),
                ["ean"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Pattern = "^[0-9]{13}$" },
                // Feature 015: the percent, its source and the eligibility of the line (contract SaleLineInputCustomerFields).
                ["lineDiscountPercent"] = new OpenApiSchema { Type = JsonSchemaType.Number | JsonSchemaType.Null, Format = "double" },
                ["lineDiscountSource"] = Ref("LineDiscountSource"),
                ["customerDiscountEligible"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
            },
        };
        if (schemas.TryGetValue("SaleInput", out var saleInput) && saleInput is OpenApiSchema { Properties: { } saleProperties })
        {
            saleProperties["lines"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MinItems = 1,
                MaxItems = 200,
                Items = Ref("SaleLineInput"),
            };
        }

        if (schemas.TryGetValue("SaleLine", out var line) && line is OpenApiSchema { Properties: { } lineProperties } lineSchema)
        {
            lineSchema.Required = new HashSet<string>
            {
                "position", "articleId", "articleName", "count", "unitPrice", "lineDiscount", "distributedDiscount", "lineTotal", "taxRate", "account",
                "lineDiscountSource", "customerDiscountEligible",
            };
            lineProperties["lineDiscountSource"] = Ref("LineDiscountSourceStored");
            foreach (var money in new[] { "unitPrice", "lineDiscount", "distributedDiscount", "lineTotal" })
            {
                lineProperties[money] = Ref("Money");
            }
        }

        if (schemas.TryGetValue("TaxTotal", out var taxTotal) && taxTotal is OpenApiSchema { Properties: { } taxProperties } taxSchema)
        {
            taxSchema.Required = new HashSet<string> { "taxRate", "gross", "net", "tax" };
            foreach (var money in new[] { "gross", "net", "tax" })
            {
                taxProperties[money] = Ref("Money");
            }
        }

        // The journal row and the details of a transaction: the kind is the named enum, the amounts are money.
        if (schemas.TryGetValue("RegisterTransaction", out var row) && row is OpenApiSchema { Properties: { } rowProperties } rowSchema)
        {
            rowSchema.Required = new HashSet<string> { "id", "number", "kind", "recordedAt", "recordedBy", "amount", "balanceAfter" };
            rowProperties["kind"] = Ref("TransactionKind");
            rowProperties["amount"] = Ref("Money");
            rowProperties["balanceAfter"] = Ref("Money");
        }

        if (schemas.TryGetValue("RegisterTransactionDetails", out var details) && details is OpenApiSchema { Properties: { } detailProperties } detailSchema)
        {
            detailSchema.Required = new HashSet<string>
            {
                "id", "number", "kind", "recordedAt", "recordedBy", "amount", "balanceAfter", "register", "businessDay",
            };
            detailProperties["kind"] = Ref("TransactionKind");
            detailProperties["amount"] = Ref("Money");
            detailProperties["balanceAfter"] = Ref("Money");
        }

        schemas["DayFigures"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string>
            {
                "openingBalance", "salesCount", "grossTurnover", "returnsTotal", "cancellationsCount", "cancellationsTotal", "discountsTotal",
                "taxTotals", "deposits", "withdrawals", "expectedBalance", "lastNumber",
                "cashTurnover", "cardTurnover", "cardCount", "paymentMethods", "cardPayments",
                "salesGross", "cancellationsGross",
            },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["openingBalance"] = Ref("Money"),
                ["salesCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["grossTurnover"] = Ref("Money"),
                ["returnsTotal"] = Ref("Money"),
                ["cancellationsCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["cancellationsTotal"] = Ref("Money"),
                ["discountsTotal"] = Ref("Money"),
                ["taxTotals"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = Ref("TaxTotal") },
                ["deposits"] = Ref("Money"),
                ["withdrawals"] = Ref("Money"),
                ["expectedBalance"] = Ref("Money"),
                ["lastNumber"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["cashTurnover"] = Ref("Money"),
                ["cardTurnover"] = Ref("Money"),
                ["cardCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["paymentMethods"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = Ref("PaymentMethodFigure") },
                ["cardPayments"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = Ref("DayCardPayment") },
                // Issue #120: the gross sales and cancellations (all payment methods) of the closing calculation.
                ["salesGross"] = Ref("Money"),
                ["cancellationsGross"] = Ref("Money"),
            },
        };

        // Feature 013: the rows of the payment-method and card-payment figures (contract PaymentMethodFigure, DayCardPayment).
        if (schemas.TryGetValue("PaymentMethodFigure", out var methodFigure) && methodFigure is OpenApiSchema { Properties: { } methodProperties } methodSchema)
        {
            methodSchema.Required = new HashSet<string> { "method", "count", "total" };
            methodProperties["method"] = EnumSchema(["cash", "card"]);
            methodProperties["total"] = Ref("Money");
        }

        if (schemas.TryGetValue("DayCardPayment", out var cardRow) && cardRow is OpenApiSchema { Properties: { } cardRowProperties } cardRowSchema)
        {
            cardRowSchema.Required = new HashSet<string> { "recordedAt", "number", "kind", "amount", "terminalName" };
            cardRowProperties["kind"] = EnumSchema(["sale", "cancellation"]);
            cardRowProperties["amount"] = Ref("Money");
        }

        // The day is absent (null) while the register has no day to show; the contract does not require it.
        schemas["RegisterOverview"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "register", "balance", "dayStatus", "transactions", "page", "totalCount" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["register"] = Ref("Register"),
                ["balance"] = Ref("Money"),
                ["dayStatus"] = Ref("DayStatus"),
                ["day"] = new OpenApiSchema
                {
                    OneOf = [Ref("RegisterOverviewDay"), new OpenApiSchema { Type = JsonSchemaType.Null }],
                },
                ["transactions"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = Ref("RegisterTransaction") },
                ["page"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["totalCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
            },
        };
        // The day closing (US2): the input has two required members; the closing references money and the figures snapshot.
        if (schemas.TryGetValue("DayClosingInput", out var closingInput) && closingInput is OpenApiSchema { Properties: { } inputProperties } inputSchema)
        {
            inputSchema.Required = new HashSet<string> { "counted", "expectedLastNumber" };
            inputProperties["counted"] = Ref("Money");
            inputProperties["expectedLastNumber"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Minimum = "0" };
        }

        if (schemas.TryGetValue("DayClosing", out var closing) && closing is OpenApiSchema { Properties: { } closingProperties } closingSchema)
        {
            closingSchema.Required = new HashSet<string> { "id", "date", "counted", "expected", "lastNumber", "figures", "closedAt", "closedBy", "canReopen" };
            closingProperties["counted"] = Ref("Money");
            closingProperties["expected"] = Ref("Money");
            closingProperties["figures"] = Ref("DayFigures");
            closingProperties["lastNumber"] = new OpenApiSchema { Type = JsonSchemaType.Integer };
        }

        if (schemas.TryGetValue("DayClosingPage", out var closingPage) && closingPage is OpenApiSchema { Properties: { } pageProperties } pageSchema)
        {
            pageSchema.Required = new HashSet<string> { "items", "page", "totalCount" };
            pageProperties["page"] = new OpenApiSchema { Type = JsonSchemaType.Integer };
            pageProperties["totalCount"] = new OpenApiSchema { Type = JsonSchemaType.Integer };
        }

        if (schemas.TryGetValue("RegisterOverviewDay", out var overviewDay) && overviewDay is OpenApiSchema { Properties: { } dayProperties } daySchema)
        {
            daySchema.Required = new HashSet<string> { "date", "status", "figures" };
            dayProperties["figures"] = Ref("DayFigures");
        }
    }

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

        Shape("LocationRef", ["id", "name", "isActive"]);
        Shape("ReasonRef", ["id", "name", "fixedKind"], ("fixedKind", "FixedKind"));
        Shape("MovementRef", ["id", "type", "status", "createdAt", "effectiveAt", "inventoryRun"], ("type", "MovementType"), ("status", "MovementStatus"));
        Shape("LineArticle", ["id", "name", "isActive", "mainEan"]);
        Shape("MovementStamp", ["at", "by"]);
        Shape(
            "StockMovementLine",
            ["id", "article", "articleName"],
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
                    articleProperties["stockTotal"] = new OpenApiSchemaReference("Quantity", document);
                }

                articleProperties["stockAtLocation"] = new OpenApiSchemaReference("Quantity", document);
            }
        }

        Shape(
            "LookupArticle",
            ["id", "name", "vendor", "isActive", "eans", "mainEan", "sellingPrice", "stockTotal", "customerDiscountEligible"],
            ("stockTotal", "Quantity"),
            ("stockAtLocation", "Quantity"));
        // The movements of an article (feature 005, C8): every property is required, the change is a Quantity.
        Shape("ArticleMovementRow", ["movement", "finalizedAt", "reason", "location", "change"], ("change", "Quantity"));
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

    /// <summary>
    /// Printer schemas (feature 011). The DTOs carry the model, type and status as strings, so their enum schemas are added here;
    /// <c>PrinterRefusal</c> is the problem with a code on the refused answers (409, 503 and the connector's 403 for a refused
    /// assertion); the hand-read connector bodies get their contract's required properties and formats. The state report is read
    /// by hand: its document shows the wire fields (<c>status</c>, <c>message</c>, <c>queue</c>, <c>queueMore</c>) only.
    /// </summary>
    /// <summary>
    /// The card terminal enums and references of feature 013 (contract <c>CardTerminalStatus</c>, <c>CardTerminalRefusal</c>, <c>CardTerminalInput</c>):
    /// the status of every terminal schema is the enum, the refusal codes are the contract's, and both pairing fields are required.
    /// </summary>
    private static void ShapeCardTerminalSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["CardTerminalStatus"] = EnumSchema(["online", "offline", "busy", "busyUnclear", "lockInactive", "inactive"]);
        foreach (var name in new[] { "CardTerminalSummary", "CardTerminal", "CardTerminalDetails" })
        {
            if (schemas.TryGetValue(name, out var schema) && schema is OpenApiSchema shaped && shaped.Properties is { } properties && properties.ContainsKey("status"))
            {
                properties["status"] = new OpenApiSchemaReference("CardTerminalStatus", document);
            }
        }

        schemas["MenuLockState"] = EnumSchema(["active", "inactive", "unavailable", "unknown"]);
        if (schemas.TryGetValue("MenuLock", out var lockSchema) && lockSchema is OpenApiSchema lockShaped && lockShaped.Properties is { } lockProperties)
        {
            if (lockProperties.ContainsKey("state"))
            {
                lockProperties["state"] = new OpenApiSchemaReference("MenuLockState", document);
            }
        }

        if (schemas.TryGetValue("CardTerminalRefusal", out var refusal) && refusal is OpenApiSchema refusalSchema)
        {
            refusalSchema.Required = new HashSet<string> { "code" };
            if (refusalSchema.Properties is { } refusalProperties && refusalProperties.ContainsKey("code"))
            {
                refusalProperties["code"] = EnumSchema(["pairingCodeInvalid", "terminalOffline", "serviceUnavailable", "configuration", "terminalAssigned", "cardPaymentRunning", "pinUnavailable"]);
            }
        }

        if (schemas.TryGetValue("CardTerminalInput", out var input) && input is OpenApiSchema inputSchema)
        {
            inputSchema.Required = new HashSet<string> { "name", "pairingCode" };
        }

        // Nullable reference members are required by default in the generated document; the contract makes only the members below required.
        SetRequired("MenuLock", "active", "state");
        SetRequired("CardTerminalDetails", "id", "name", "status", "isActive", "menuLock", "registers", "etag", "deviceModel", "created", "lastChanged");
        foreach (var name in new[] { "Register", "RegisterDetails" })
        {
            if (schemas.TryGetValue(name, out var register) && register is OpenApiSchema registerSchema)
            {
                registerSchema.Required?.Remove("cardTerminal");
            }
        }

        void SetRequired(string name, params string[] required)
        {
            if (schemas.TryGetValue(name, out var schema) && schema is OpenApiSchema shaped)
            {
                shaped.Required = new HashSet<string>(required);
            }
        }
    }

    /// <summary>
    /// Card payments (feature 013, US1): the status and payment method are named enums, money members reference <c>Money</c>, the start body
    /// names the sale and the cash part as required, <c>sale</c> of a payment is the recorded transaction or the stored request, and the card
    /// part and amount of a transaction are added to the transaction schemas.
    /// </summary>
    private static void ShapeCardPaymentSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        OpenApiSchemaReference Ref(string name) => new(name, document);

        schemas["CardPaymentStatus"] = EnumSchema(["starting", "running", "timingOut", "unclear", "succeeded", "failed", "aborted", "timedOut", "resolvedFailed"]);
        schemas["PaymentMethod"] = EnumSchema(["cash", "card", "cashAndCard"]);

        if (schemas.TryGetValue("CardPaymentStart", out var start) && start is OpenApiSchema { Properties: { } startProperties } startSchema)
        {
            startSchema.Required = new HashSet<string> { "sale", "cashPart" };
            startProperties["sale"] = Ref("SaleInput");
            startProperties["cashPart"] = Ref("Money");
            startProperties["given"] = new OpenApiSchema { OneOf = [Ref("Money"), new OpenApiSchema { Type = JsonSchemaType.Null }] };
        }

        if (schemas.TryGetValue("CardPayment", out var payment) && payment is OpenApiSchema { Properties: { } properties } paymentSchema)
        {
            paymentSchema.Required = new HashSet<string> { "id", "saleId", "status", "active", "total", "cashPart", "amount", "terminal", "startedAt", "deadline" };
            properties["status"] = Ref("CardPaymentStatus");
            properties["progress"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String | JsonSchemaType.Null,
                Enum = [JsonValue.Create("waitingForCard"), JsonValue.Create("waitingForPin"), JsonValue.Create("waitingForSignature"), JsonValue.Create("processing"), null!],
            };
            foreach (var money in new[] { "total", "cashPart", "amount" })
            {
                properties[money] = Ref("Money");
            }

            foreach (var money in new[] { "given", "change" })
            {
                properties[money] = new OpenApiSchema { OneOf = [Ref("Money"), new OpenApiSchema { Type = JsonSchemaType.Null }] };
            }

            properties["failureCode"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String | JsonSchemaType.Null,
                Enum =
                [
                    JsonValue.Create("declined"), JsonValue.Create("aborted"), JsonValue.Create("timedOut"), JsonValue.Create("terminalOffline"),
                    JsonValue.Create("terminalBusy"), JsonValue.Create("serviceUnavailable"), JsonValue.Create("configuration"),
                    JsonValue.Create("resolvedFailed"), null!,
                ],
            };
            properties["terminal"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Required = new HashSet<string> { "name" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["id"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = "uuid" },
                    ["name"] = new OpenApiSchema { Type = JsonSchemaType.String },
                },
            };
            properties["sale"] = new OpenApiSchema { OneOf = [Ref("RegisterTransactionDetails"), Ref("SaleInput")] };
        }

        if (schemas.TryGetValue("CardPart", out var part) && part is OpenApiSchema { Properties: { } partProperties } partSchema)
        {
            partSchema.Required = new HashSet<string> { "amount", "terminalName" };
            partProperties["amount"] = Ref("Money");
        }

        foreach (var name in new[] { "RegisterTransaction", "RegisterTransactionDetails" })
        {
            if (schemas.TryGetValue(name, out var transaction) && transaction is OpenApiSchema { Properties: { } transactionProperties })
            {
                transactionProperties["paymentMethod"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Null,
                    Enum = [JsonValue.Create("cash"), JsonValue.Create("card"), JsonValue.Create("cashAndCard"), null!],
                };
            }
        }

        if (schemas.TryGetValue("RegisterTransactionDetails", out var details) && details is OpenApiSchema { Properties: { } detailProperties } detailSchema)
        {
            detailProperties["cardAmount"] = new OpenApiSchema { OneOf = [Ref("Money"), new OpenApiSchema { Type = JsonSchemaType.Null }] };
            detailProperties["card"] = new OpenApiSchema { OneOf = [Ref("CardPart"), new OpenApiSchema { Type = JsonSchemaType.Null }] };
            detailSchema.Required?.Remove("cardAmount");
            detailSchema.Required?.Remove("card");
        }

        if (schemas.TryGetValue("RegisterTransaction", out var row) && row is OpenApiSchema rowSchema)
        {
            rowSchema.Required?.Remove("paymentMethod");
        }
    }

    private static void ShapePrinterSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["PrinterModel"] = EnumSchema(["LW450"]);
        schemas["PrinterType"] = EnumSchema(["label"]);
        schemas["PrinterStatus"] = EnumSchema(["notSetUp", "notConnected", "switchedOff", "ready", "paused", "noLabels", "error"]);

        if (schemas.ContainsKey("ProblemDetails"))
        {
            schemas["PrinterRefusal"] = new OpenApiSchema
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
                            ["code"] = EnumSchema(["defaultPrinter", "printerUnavailable", "identityProviderUnavailable", "printerAssertionInvalid"]),
                            ["printerStatus"] = new OpenApiSchemaReference("PrinterStatus", document),
                        },
                    },
                ],
            };
        }

        void Shape(string name, string[] required, (string Property, string Target)[] references, string[] formats)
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

            foreach (var format in formats)
            {
                var (property, value) = (format.Split(':')[0], format.Split(':')[1]);
                if (shaped.Properties?.TryGetValue(property, out var current) == true && current is OpenApiSchema typed)
                {
                    typed.Format = value;
                }
            }
        }

        var printerReferences = new[] { ("model", "PrinterModel"), ("type", "PrinterType"), ("status", "PrinterStatus") };
        const string printerRequired = "id,name,model,type,isDefault,status,available";
        Shape("PrinterResponse", printerRequired.Split(','), printerReferences, []);
        // The setup is omitted (not null) for callers without printers.manage, so it is a plain reference, not a nullable one.
        Shape("PrinterDetailsResponse", [.. printerRequired.Split(','), "queue", "queueMore"], [.. printerReferences, ("setup", "PrinterSetup")], []);
        Shape("PrinterInput", ["name", "model"], [("model", "PrinterModel")], []);
        Shape("PrinterQueueEntry", ["handedOverAt", "labelCount", "state"], [], []);
        Shape("PrinterSetup", ["printerId", "tenantId", "connectorClientId", "kilianScope", "kilianBaseUrl", "installCommand"], [], ["tenantId:uuid", "connectorClientId:uuid", "kilianBaseUrl:uri"]);
        Shape("ConnectorNegotiation", ["url"], [], ["url:uri"]);
        Shape("ConnectorStateReport", ["status", "queue"], [], []);
        Shape("ConnectorCommandResult", ["outcome"], [], []);
        Shape("QueueClearResult", ["outcome"], [], []);

        if (schemas.TryGetValue("PrinterQueueEntry", out var entry) && entry is OpenApiSchema entrySchema)
        {
            entrySchema.Properties!["state"] = EnumSchema(["waiting", "printing", "error"]);
        }

        if (schemas.TryGetValue("ConnectorStateReport", out var report) && report is OpenApiSchema reportSchema)
        {
            // The wire field is "status" (read by hand); the record's own names "statusText" and "queueError" are not on the wire.
            reportSchema.Properties!.Remove("statusText");
            reportSchema.Properties.Remove("queueError");
            reportSchema.Properties["status"] = EnumSchema(["ready", "paused", "noLabels", "error", "switchedOff"]);
        }

        if (schemas.TryGetValue("ConnectorCommandResult", out var commandResult) && commandResult is OpenApiSchema commandSchema)
        {
            commandSchema.Properties!["outcome"] = EnumSchema(["done", "failed"]);
        }

        if (schemas.TryGetValue("QueueClearResult", out var clearResult) && clearResult is OpenApiSchema clearSchema)
        {
            clearSchema.Properties!["outcome"] = EnumSchema(["done", "failed", "unknown"]);
        }

        // Refused answers with a code (PrinterRefusal); the connector's 403 is a ProblemDetails, or a PrinterRefusal for a refused assertion.
        var refusedStatuses = new Dictionary<string, string[]>
        {
            ["deletePrinter"] = ["409", "503"],
            ["uploadPrinterCertificate"] = ["503"],
            ["removePrinterCertificate"] = ["503"],
            ["clearPrinterQueue"] = ["409"],
        };
        string[] connectorOperations = ["negotiatePrinterConnector", "reportPrinterState", "fetchLabelJob", "reportLabelJobResult", "reportPrinterCommandResult"];

        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(o => o.Value))
        {
            if (operation.OperationId is null)
            {
                continue;
            }

            if (refusedStatuses.TryGetValue(operation.OperationId, out var statuses))
            {
                foreach (var status in statuses)
                {
                    if (operation.Responses?.TryGetValue(status, out var refusal) == true && refusal is OpenApiResponse refusalResponse)
                    {
                        refusalResponse.Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference("PrinterRefusal", document) },
                        };
                    }
                }
            }
            else if (connectorOperations.Contains(operation.OperationId)
                && operation.Responses?.TryGetValue("403", out var forbidden) == true && forbidden is OpenApiResponse forbiddenResponse)
            {
                forbiddenResponse.Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new()
                    {
                        Schema = new OpenApiSchema
                        {
                            OneOf =
                            [
                                new OpenApiSchemaReference("ProblemDetails", document),
                                new OpenApiSchemaReference("PrinterRefusal", document),
                            ],
                        },
                    },
                };
            }
        }
    }

    private static OpenApiSchema EnumSchema(IEnumerable<string> values) => new()
    {
        Type = JsonSchemaType.String,
        Enum = [.. values.Select(v => (JsonNode)JsonValue.Create(v)!)],
    };
}
