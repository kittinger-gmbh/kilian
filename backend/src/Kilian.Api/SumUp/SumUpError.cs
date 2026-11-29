using System.Text.Json;

namespace Kilian.Api.SumUp;

/// <summary>The SumUp operations KILIAN calls. Used to map responses to KILIAN codes (research R11).</summary>
public enum SumUpOperation
{
    PairReader,
    RenameReader,
    DeleteReader,
    SetMenuLock,
    GetStatus,
    CreateCheckout,
    GetCheckout,
    Terminate,
    FindTransaction,
    Refund,
}

/// <summary>A failed SumUp call as KILIAN sees it: a code for the frontend and whether the reader is no longer paired at SumUp. Never SumUp text.</summary>
/// <param name="Code">The KILIAN failure code (contracts/sumup.md#error-mapping).</param>
/// <param name="Unpaired">True when SumUp answered 404 for the reader: it was removed at SumUp.</param>
public sealed record SumUpFailure(string Code, bool Unpaired = false);

/// <summary>Maps SumUp responses to KILIAN failure codes (contracts/sumup.md#error-mapping, research R11).</summary>
public static class SumUpError
{
    /// <summary>Maps a non-success SumUp response of <paramref name="operation"/> to a KILIAN failure. The body is parsed, never returned.</summary>
    public static SumUpFailure Map(SumUpOperation operation, int status, string? body)
    {
        var (code, problemType) = ParseBody(body);

        if (operation == SumUpOperation.PairReader && status is 400 or 404 or 409)
        {
            return new SumUpFailure("pairingCodeInvalid");
        }

        if (code == "READER_BUSY")
        {
            return new SumUpFailure("terminalBusy");
        }

        if (code == "READER_OFFLINE" || problemType == "reader-offline")
        {
            return new SumUpFailure("terminalOffline");
        }

        if (code is "PAYMENT_METHOD_NOT_ALLOWED" or "INVALID_AFFILIATE_KEY")
        {
            return new SumUpFailure("configuration");
        }

        switch (code)
        {
            case "UNSUPPORTED_FIRMWARE_VERSION":
                return new SumUpFailure("unsupportedFirmware");
            case "UNSUPPORTED_DEVICE_MODEL":
                return new SumUpFailure("unsupportedModel");
            case "READER_ACTION_FAILED":
                return new SumUpFailure("actionFailed");
            case "READER_ACTION_TIMEOUT":
                return new SumUpFailure("timeout");
        }

        // SumUp documents the settings 422 as invalid settings, offline, unsupported model or firmware, or "could not apply the
        // update", with READER_OFFLINE (handled above) as the only code: any other 422 is a refusal by the reader, not an outage.
        if (operation == SumUpOperation.SetMenuLock && status == 422)
        {
            return new SumUpFailure("actionFailed");
        }

        if (status == 404)
        {
            return new SumUpFailure("terminalOffline", Unpaired: true);
        }

        if (operation == SumUpOperation.Refund)
        {
            if (status == 403)
            {
                return new SumUpFailure("refundNotAllowed");
            }

            if (status == 409)
            {
                return new SumUpFailure("notRefundable");
            }
        }

        return status is 401 or 403
            ? new SumUpFailure("configuration")
            : new SumUpFailure("serviceUnavailable");
    }

    /// <summary>The SumUp error code or problem type of a response body, for the log (never shown to users).</summary>
    public static string? Describe(string? body)
    {
        var (code, problemType) = ParseBody(body);
        return code ?? problemType;
    }

    /// <summary>The first error code (<c>errors[0].code</c> or <c>code</c>) and the last segment of the problem <c>type</c>, if any.</summary>
    private static (string? Code, string? ProblemType) ParseBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            // Three documented shapes (developer.sumup.com/tools/errors): the reader endpoints' legacy `errors` OBJECT with `type`
            // (READER_OFFLINE, READER_BUSY, …), an `errors` ARRAY with `code` (refunds), and top-level `code` / `error_code`.
            string? code = null;
            if (root.TryGetProperty("errors", out var errors))
            {
                if (errors.ValueKind == JsonValueKind.Object && errors.TryGetProperty("type", out var legacyType)
                    && legacyType.ValueKind == JsonValueKind.String)
                {
                    code = legacyType.GetString();
                }
                else if (errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0 && errors[0].ValueKind == JsonValueKind.Object
                    && errors[0].TryGetProperty("code", out var errorCode) && errorCode.ValueKind == JsonValueKind.String)
                {
                    code = errorCode.GetString();
                }
            }

            if (code is null)
            {
                foreach (var name in new[] { "code", "error_code" })
                {
                    if (root.TryGetProperty(name, out var topCode) && topCode.ValueKind == JsonValueKind.String)
                    {
                        code = topCode.GetString();
                        break;
                    }
                }
            }

            string? problemType = null;
            if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() is { } typeUri)
            {
                problemType = typeUri[(typeUri.LastIndexOf('/') + 1)..];
            }

            return (code, problemType);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
