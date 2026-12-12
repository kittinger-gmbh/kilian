using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

public static partial class OpenApiExtensions
{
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
}
