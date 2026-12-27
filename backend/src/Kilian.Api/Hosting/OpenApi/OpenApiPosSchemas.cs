using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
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
    /// The sale input and output and the register's day schemas (contract: SaleLineInput, SaleCount, SaleLine, TaxTotal, TransactionKind,
    /// RegisterTransaction, RegisterTransactionDetails, DayFigures, RegisterOverview). The generator emits plain strings and numbers, inlines
    /// the basket lines and requires every property; the contract names the money and count types and lists its own required members.
    /// </summary>
    private static void ShapeSaleAndDaySchemas(OpenApiDocument document, IDictionary<string, IOpenApiSchema> schemas)
    {
        OpenApiSchemaReference Ref(string name) => new(name, document);
        OpenApiSchema NullableMoney() => new() { OneOf = [Ref("Money"), new OpenApiSchema { Type = JsonSchemaType.Null }] };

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
                // Feature 017: a price the cashier typed; not recorded (research R9).
                ["priceEntered"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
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
            // Feature 017: null without lines on a Verrechnungskonto.
            detailProperties["clearingTotal"] = NullableMoney();
        }

        schemas["DayFigures"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string>
            {
                "openingBalance", "salesCount", "grossTurnover", "returnsTotal", "cancellationsCount", "cancellationsTotal", "discountsTotal",
                "taxTotals", "deposits", "withdrawals", "expectedBalance", "lastNumber",
                "cashTurnover", "cardTurnover", "cardCount", "paymentMethods", "cardPayments",
                "salesGross", "cancellationsGross", "clearingTotal",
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
                // Feature 017: the amounts on a Verrechnungskonto; null on a day without such lines.
                ["clearingTotal"] = NullableMoney(),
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
}
