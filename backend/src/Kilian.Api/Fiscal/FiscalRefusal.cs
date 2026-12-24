namespace Kilian.Api.Fiscal;

/// <summary>The 409 refusals of the fiscal endpoints (contract <c>Refusal</c>): a problem whose <c>code</c> names the reason and whose <c>details</c> carry the data.</summary>
public static class FiscalRefusal
{
    public const string QueueUnknown = "queueUnknown";
    public const string QueueInUse = "queueInUse";
    public const string StartReceiptExists = "startReceiptExists";
    public const string CertificateInUse = "certificateInUse";
    public const string ConfirmationMismatch = "confirmationMismatch";
    public const string DayOpen = "dayOpen";
    public const string ExportRange = "exportRange";

    /// <summary>The DEP export is made in the fiskaltrust portal, not by KILIAN (research R26, variant B of T125).</summary>
    public const string ExportViaPortal = "exportViaPortal";

    // The checks of the fiskaltrust cloud cashbox (T124).
    public const string FiscalNotConfigured = "fiscalNotConfigured";
    public const string FiscalUnreachable = "fiscalUnreachable";
    public const string FiscalCredentialsRejected = "fiscalCredentialsRejected";

    /// <summary>A 409 with <paramref name="code"/> and optional <paramref name="details"/>.</summary>
    public static IResult Of(string code, IReadOnlyDictionary<string, object?>? details = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        if (details is { Count: > 0 })
        {
            extensions["details"] = details;
        }

        return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: extensions);
    }
}

/// <summary>The contract's <c>Refusal</c> schema as the OpenAPI generator sees it (the answers themselves are problem details).</summary>
public sealed record FiscalRefusalBody(string Code, Dictionary<string, object?>? Details);
