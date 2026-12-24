using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Kilian.Api.Fiscal;

/// <summary>A text signature item of a response.</summary>
public sealed record FiscalTextSignature(string Caption, string Data, long Format, long Type);

/// <summary>The fields KILIAN keeps of a cloud cashbox response.</summary>
public sealed record FiscalResponse(
    string ReceiptIdentification,
    string CashBoxIdentification,
    long State,
    DateTimeOffset ReceiptMoment,
    string? QrData,
    string? QrCaption,
    string? CertificateSerial,
    IReadOnlyList<FiscalTextSignature> TextSignatures,
    FiscalReceiptStatus Status);

/// <summary>A response is refused; <see cref="Code"/> is the stable error code.</summary>
public sealed class FiscalResponseException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Parses the PosSystem API v2 response of a signed receipt (pure; research R5 and R6). Refuses a Kassen-ID that differs from the register's,
/// a body over 64 KB, an error state (<c>0xEEEE_EEEE</c>, for example a lookup that found nothing) and a body without the required fields.
/// </summary>
public static class FiscalResponseParser
{
    /// <summary>The largest body accepted, in bytes.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    private const long DeviceFailedBit = 0x02;
    private const long QrFormat = 0x03;

    /// <summary>The QR item's <c>ftSignatureType</c> (<c>0x4154_2000_0000_0001</c>).</summary>
    private const long QrType = 0x4154_2000_0000_0001;

    /// <summary>The 1-based field of the RKSV machine-readable code that holds the certificate serial (13 fields behind the leading underscore).</summary>
    private const int CertificateSerialField = 11;

    /// <summary>Whether <paramref name="state"/> is a cloud cashbox error state (<c>0x4154_2000_EEEE_EEEE</c>).</summary>
    public static bool IsErrorState(long state) => (state & 0xFFFF_FFFFL) == 0xEEEE_EEEEL;

    /// <summary>Parses <paramref name="body"/>.</summary>
    /// <param name="body">The response JSON.</param>
    /// <param name="expectedCashBoxIdentification">The register's Kassen-ID once known; <c>null</c> skips the comparison.</param>
    /// <param name="late">Whether the request was a late-signing request (then a signed answer is <see cref="FiscalReceiptStatus.SignedLate"/>).</param>
    /// <exception cref="FiscalResponseException"><c>bodyTooLarge</c>, <c>invalidResponse</c>, <c>errorState</c> or <c>cashBoxMismatch</c>.</exception>
    public static FiscalResponse Parse(string body, string? expectedCashBoxIdentification, bool late)
    {
        if (Encoding.UTF8.GetByteCount(body) > MaxBodyBytes)
            throw new FiscalResponseException("bodyTooLarge", "The response is larger than 64 KB.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw Invalid("The response is not JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw Invalid("The response is not an object.");

            var state = ReadLong(root, "ftState") ?? throw Invalid("ftState is missing.");
            if (IsErrorState(state))
            {
                var message = root.TryGetProperty("ftStateData", out var data) && data.ValueKind == JsonValueKind.Object
                    && data.TryGetProperty("Message", out var text) && text.ValueKind == JsonValueKind.String
                    ? text.GetString() : null;
                throw new FiscalResponseException("errorState", "The cloud cashbox answered with an error state" + (message is null ? "." : ": " + message));
            }

            var identification = ReadString(root, "ftReceiptIdentification") ?? throw Invalid("ftReceiptIdentification is missing.");
            var cashBox = ReadString(root, "ftCashBoxIdentification") ?? throw Invalid("ftCashBoxIdentification is missing.");
            if (expectedCashBoxIdentification is not null && !string.Equals(cashBox, expectedCashBoxIdentification, StringComparison.Ordinal))
                throw new FiscalResponseException("cashBoxMismatch", "The Kassen-ID does not belong to this register.");

            if (ReadString(root, "ftReceiptMoment") is not { } momentText
                || !DateTimeOffset.TryParse(momentText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment))
                throw Invalid("ftReceiptMoment is missing.");

            string? qrData = null, qrCaption = null;
            var texts = new List<FiscalTextSignature>();
            if (root.TryGetProperty("ftSignatures", out var signatures) && signatures.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in signatures.EnumerateArray())
                {
                    var format = ReadLong(item, "ftSignatureFormat") ?? 0;
                    var type = ReadLong(item, "ftSignatureType") ?? 0;
                    var itemData = ReadString(item, "Data") ?? "";
                    var caption = ReadString(item, "Caption") ?? "";
                    if (format == QrFormat && type == QrType && qrData is null)
                    {
                        qrData = itemData;
                        qrCaption = caption;
                    }
                    else if (format != QrFormat)
                    {
                        texts.Add(new FiscalTextSignature(caption, itemData, format, type));
                    }
                }
            }

            var status = (state & DeviceFailedBit) != 0 ? FiscalReceiptStatus.DeviceFailed : late ? FiscalReceiptStatus.SignedLate : FiscalReceiptStatus.Signed;
            return new FiscalResponse(identification, cashBox, state, moment, qrData, qrCaption, CertificateSerial(qrData), texts, status);
        }
    }

    private static string? CertificateSerial(string? qrData)
    {
        if (qrData is not { Length: > 0 } || qrData[0] != '_')
            return null;
        var fields = qrData[1..].Split('_');
        return fields.Length >= CertificateSerialField && fields[CertificateSerialField - 1].Length > 0 ? fields[CertificateSerialField - 1] : null;
    }

    private static FiscalResponseException Invalid(string message) => new("invalidResponse", message);

    private static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    /// <summary>Reads a JSON number as a <c>long</c>; values above <c>long.MaxValue</c> keep their bits.</summary>
    private static long? ReadLong(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
            return null;
        if (value.TryGetInt64(out var signed))
            return signed;
        return value.TryGetUInt64(out var unsigned) ? unchecked((long)unsigned) : null;
    }
}
