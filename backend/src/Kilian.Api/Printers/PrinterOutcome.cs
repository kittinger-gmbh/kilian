using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Printers;

/// <summary>The refusals of a printer write that <see cref="DomainRefusal"/> does not cover; the endpoint maps each to its problem answer.</summary>
internal enum PrinterProblem
{
    /// <summary>428: the <c>If-Match</c> header is missing.</summary>
    PreconditionRequired,

    /// <summary>415: the body is not JSON.</summary>
    UnsupportedMediaType,

    /// <summary>400 with the field error <c>"" : invalidBody</c>.</summary>
    InvalidBody,

    /// <summary>409 <c>defaultPrinter</c>: the default is deleted only when it is the last label printer.</summary>
    DefaultPrinter,

    /// <summary>503 <c>identityProviderUnavailable</c>: Microsoft Entra refused the credential sync.</summary>
    IdentityProviderUnavailable,
}

/// <summary>A refusal of a printer write: either a <see cref="DomainRefusal"/> or a <see cref="PrinterProblem"/>.</summary>
internal sealed record PrinterRefusal(DomainRefusal? Domain, PrinterProblem? Problem)
{
    public static implicit operator PrinterRefusal(DomainRefusal refusal) => new(refusal, null);

    public static implicit operator PrinterRefusal(PrinterProblem problem) => new(null, problem);
}

/// <summary>
/// What a printer write needs of the HTTP request, without the request itself: the <c>If-Match</c> header and the body, which is read
/// only after the existence and <c>If-Match</c> checks (research R4).
/// </summary>
internal sealed record PrinterRequest(string? IfMatch, bool JsonContentType, Func<CancellationToken, Task<JsonElement?>> ReadObject);

/// <summary>The result of a printer write: the printer's id, or field <see cref="Errors"/>, or a <see cref="Refusal"/>.</summary>
internal sealed record PrinterOutcome(Guid? Id, Dictionary<string, string[]>? Errors, PrinterRefusal? Refusal);
