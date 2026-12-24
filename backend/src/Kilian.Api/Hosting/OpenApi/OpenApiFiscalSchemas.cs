using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
    /// <summary>Feature 012: the contract's name of a fiscal DTO whose type name differs from its schema, or <c>null</c>.</summary>
    private static string? FiscalSchemaName(Type type) => type.Namespace != "Kilian.Api.Fiscal" ? null : type.Name switch
    {
        nameof(Fiscal.FiscalRefusalBody) => "Refusal",
        nameof(Fiscal.RegisterFiscalResponse) => "RegisterFiscal",
        nameof(Fiscal.FiscalStampResponse) => "FiscalStamp",
        nameof(Fiscal.PrinterRefResponse) => "PrinterRef",
        nameof(Fiscal.FiscalOutageResponse) => "FiscalOutage",
        nameof(Fiscal.FiscalExportResponse) => "FiscalExport",
        nameof(Fiscal.FiscalSettingsResponse) => "FiscalSettings",
        nameof(Fiscal.FiscalConnectionResponse) => "FiscalConnection",
        nameof(Fiscal.SpecialReceiptRowResponse) => "SpecialReceiptRow",
        nameof(Fiscal.SpecialReceiptPageResponse) => "SpecialReceiptPage",
        _ => null,
    };

    /// <summary>
    /// Fiscalization schemas (feature 012): the queue connection with its fiscal overview. The records carry nullable members and plain strings; the contract's required lists, enums and references are applied here.
    /// </summary>
    private static void ShapeFiscalSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;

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

        void Enum(string schemaName, string property, params string[] values)
        {
            if (schemas.TryGetValue(schemaName, out var schema) && schema is OpenApiSchema shaped && shaped.Properties?.ContainsKey(property) == true)
            {
                shaped.Properties[property] = EnumSchema(values);
            }
        }

        schemas["FiscalStatus"] = EnumSchema(["notFiscalized", "connected", "inOperation", "stopped"]);
        Shape("RegisterFiscal", ["status", "queueId", "steps", "outages", "exports", "pendingCount", "warnings"], ("status", "FiscalStatus"));
        Shape("FiscalStamp", ["at", "by"]);
        Shape("PrinterRef", ["id", "name"]);
        Shape("FiscalOutage", ["id", "kind", "startedAt", "affectedCount"], ("reported", "FiscalStamp"));
        Enum("FiscalOutage", "kind", "deviceFailed", "middlewareUnreachable");
        Shape("FiscalExport", ["id", "from", "to", "status", "requested"], ("requested", "FiscalStamp"));
        Enum("FiscalExport", "status", "requested", "ready", "failed", "externalPortal");
        Shape("Refusal", ["code"]);
        Enum("Refusal", "code", "notFiscalized", "startReceiptMissing", "startReceiptExists", "registerStopped", "notStopped", "noReceiptPrinter", "notReceiptPrinter", "printerUnavailable", "queueInUse", "queueUnknown", "middlewareNotSetUp", "middlewareNotConnected", "fiscalNotConfigured", "fiscalUnreachable", "fiscalCredentialsRejected", "companyProfileIncomplete", "missingRksvCategory", "scuStepMissing", "dayOpen", "confirmationMismatch", "exportNotReady", "exportViaPortal", "exportRange", "certificateInUse", "cardPaymentRunning", "idConflict");
        Shape("QueueConnectionInput", ["queueId"]);
        Shape("FiscalExportInput", ["from", "to"]);

        // Settings, special receipts and the receipt prints (T049, T052, T059 to T061).
        Shape("FiscalSettings", ["scuRegistered", "fiscalConnection"], ("scuRegistered", "FiscalStamp"), ("fiscalConnection", "FiscalConnection"));
        Shape("FiscalConnection", ["status", "refreshed"]);
        Enum("FiscalConnection", "status", "notConfigured", "unknown", "connected", "unreachable", "credentialsRejected");
        Shape("SpecialReceiptInput", ["id", "kind"]);
        Shape("SpecialReceiptResult", ["transactionId", "number", "kind", "fiscal", "receiptPrint"]);
        Enum("SpecialReceiptResult", "kind", "start", "null", "monthly", "yearly", "stop");
        Shape("TransactionFiscal", ["status"]);
        Enum("TransactionFiscal", "status", "pending", "signed", "signedLate", "deviceFailed");
        Shape("PrintOutcome", ["outcome"]);
        Enum("PrintOutcome", "outcome", "queued", "pending", "sent", "failed", "unknown");
        Shape("ReceiptPrintRef", ["id", "outcome"]);
        Enum("ReceiptPrintRef", "outcome", "queued", "pending", "sent", "failed", "unknown");
        Shape("ReceiptPrintResult", ["outcome", "variant", "fiscal"], ("fiscal", "TransactionFiscal"));
        Enum("ReceiptPrintResult", "outcome", "queued", "pending", "sent", "failed", "unknown");
        Enum("ReceiptPrintResult", "variant", "original", "copy", "outageOriginal");
        if (schemas.TryGetValue("ReceiptPrintResult", out var printResult) && printResult is OpenApiSchema { Properties: { } printProperties })
        {
            if (printProperties.ContainsKey("duplicateOutcome"))
            {
                printProperties["duplicateOutcome"] = NullableRef("PrintOutcome", document);
            }

            if (printProperties.ContainsKey("printerStatus"))
            {
                printProperties["printerStatus"] = NullableRef("PrinterStatus", document);
            }
        }

        // "Beleg drucken" (T077): the body, the print status of a transaction and the fiscal summary of a register tile (T079).
        Shape("ReceiptPrintInput", ["printId"]);
        Shape("ReceiptPrintSummary", ["status", "copies"]);
        Enum("ReceiptPrintSummary", "status", "notPrinted", "printed", "failed", "unknown");
        Shape("RegisterFiscalSummary", ["status", "startReceiptChecked", "printerReady", "receiptsNotPrinted"], ("status", "FiscalStatus"));
        if (schemas.TryGetValue("RegisterFiscalSummary", out var summary) && summary is OpenApiSchema { Properties: { } summaryProperties } && summaryProperties.ContainsKey("outageKind"))
        {
            summaryProperties["outageKind"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String | JsonSchemaType.Null,
                Enum = [JsonValue.Create("deviceFailed"), JsonValue.Create("middlewareUnreachable"), null!],
            };
        }

        // The recording responses of 010 and 013 carry the fiscal state and the automatic print (research R23); both are null for a transaction without them.
        // `prints` is always there (a transaction without any print is `notPrinted`).
        if (schemas.TryGetValue("RegisterTransactionDetails", out var details) && details is OpenApiSchema { Properties: { } detailProperties } detailSchema)
        {
            detailProperties["fiscal"] = NullableRef("TransactionFiscal", document);
            detailProperties["receiptPrint"] = NullableRef("ReceiptPrintRef", document);
            detailProperties["prints"] = new OpenApiSchemaReference("ReceiptPrintSummary", document);
            detailSchema.Required?.Add("prints");

            // Details extend the journal row in the contract, so they carry its `print` too (the same value as `prints`).
            detailProperties["print"] = new OpenApiSchemaReference("ReceiptPrintSummary", document);
            detailSchema.Required?.Add("print");
        }

        // Research R25: the rows of the review carry their print status, the closing the outcome of its day report and the period receipt it recorded; the closing body the denominations.
        if (schemas.TryGetValue("RegisterTransaction", out var overviewRow) && overviewRow is OpenApiSchema { Properties: { } overviewRowProperties } overviewRowSchema)
        {
            overviewRowProperties["print"] = new OpenApiSchemaReference("ReceiptPrintSummary", document);
            overviewRowSchema.Required?.Add("print");
        }

        if (schemas.TryGetValue("DayClosing", out var closingResult) && closingResult is OpenApiSchema { Properties: { } closingResultProperties })
        {
            closingResultProperties["dayReport"] = NullableRef("PrintOutcome", document);
            closingResultProperties["periodReceipt"] = NullableRef("ClosingPeriodReceipt", document);
        }

        Shape("ClosingPeriodReceipt", ["kind", "month", "transactionId", "receiptPrint"]);
        Enum("ClosingPeriodReceipt", "kind", "monthly", "yearly");
        if (schemas.TryGetValue("ClosingPeriodReceipt", out var periodReceiptSchema) && periodReceiptSchema is OpenApiSchema { Properties: { } periodReceiptProperties } && periodReceiptProperties.ContainsKey("receiptPrint"))
        {
            periodReceiptProperties["receiptPrint"] = NullableRef("ReceiptPrintRef", document);
        }

        schemas["Denomination"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "value", "count" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["value"] = new OpenApiSchema { Type = JsonSchemaType.Number },
                ["count"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Minimum = "0", Maximum = "9999" },
            },
        };
        if (schemas.TryGetValue("DayClosingInput", out var closingInputSchema) && closingInputSchema is OpenApiSchema { Properties: { } closingInputProperties })
        {
            closingInputProperties["printReport"] = new OpenApiSchema { Type = JsonSchemaType.Boolean };
            closingInputProperties["denominations"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchemaReference("Denomination", document) };
        }

        Shape("SpecialReceiptRow", ["transactionId", "number", "kind", "recordedAt", "fiscal", "print"], ("fiscal", "TransactionFiscal"), ("print", "ReceiptPrintSummary"));
        Enum("SpecialReceiptRow", "kind", "start", "null", "monthly", "yearly", "stop");

        // The register tile: the fiscal summary is part of every register response (list, details, overview).
        foreach (var registerSchemaName in new[] { "Register", "RegisterDetails" })
        {
            if (schemas.TryGetValue(registerSchemaName, out var registerSchema) && registerSchema is OpenApiSchema { Properties: { } registerProperties } registerShaped)
            {
                registerProperties["fiscal"] = new OpenApiSchemaReference("RegisterFiscalSummary", document);
                registerShaped.Required?.Add("fiscal");
            }
        }

        // 013's card payment names the recorded sale and its automatic print once it succeeded (T076).
        if (schemas.TryGetValue("CardPayment", out var payment) && payment is OpenApiSchema { Properties: { } paymentProperties })
        {
            paymentProperties["transactionId"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = "uuid" };
            paymentProperties["receiptPrint"] = NullableRef("ReceiptPrintRef", document);
        }
    }

    /// <summary>A reference to a named schema, or null (the nullable form used for optional enum properties).</summary>
    private static OpenApiSchema NullableRef(string name, OpenApiDocument document) => new()
    {
        OneOf = [new OpenApiSchemaReference(name, document), new OpenApiSchema { Type = JsonSchemaType.Null }],
    };
}
