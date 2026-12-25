using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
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
    /// Printer schemas (feature 011). The DTOs carry the model, type and status as strings, so their enum schemas are added here;
    /// <c>PrinterRefusal</c> is the problem with a code on the refused answers (409, 503 and the connector's 403 for a refused
    /// assertion); the hand-read connector bodies get their contract's required properties and formats. The state report is read
    /// by hand: its document shows the wire fields (<c>status</c>, <c>message</c>, <c>queue</c>, <c>queueMore</c>) only.
    /// </summary>
    private static void ShapePrinterSchemas(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["PrinterModel"] = EnumSchema(["LW450", "TSP143"]);
        schemas["PrinterType"] = EnumSchema(["label", "receipt"]);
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
                            ["code"] = EnumSchema(["defaultPrinter", "printerUnavailable", "identityProviderUnavailable", "printerAssertionInvalid", "notLabelPrinter", "usedByRegisters"]),
                            ["names"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } },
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
        Shape("PrinterDetailsResponse", [.. printerRequired.Split(','), "queue", "queueMore", "usedBy"], [.. printerReferences, ("setup", "PrinterSetup")], []);
        Shape("PrinterInput", ["name", "model"], [("model", "PrinterModel")], []);
        Shape("ReceiptPrinterRef", ["id", "name", "status"], [("status", "PrinterStatus")], []);
        // Exactly one of labelCount and receipt is set; neither is required on its own.
        Shape("PrinterQueueEntry", ["handedOverAt", "state"], [], []);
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
            ["setDefaultPrinter"] = ["409"],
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
}
