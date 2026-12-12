using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Printers;

/// <summary>
/// What a printer write needs of the HTTP request, without the request itself: the <c>If-Match</c> header and the body, which is read
/// only after the existence and <c>If-Match</c> checks (research R4).
/// </summary>
internal sealed record PrinterRequest(string? IfMatch, bool JsonContentType, Func<CancellationToken, Task<JsonElement?>> ReadObject);

/// <summary>The result of a printer write: the printer's id, or field <see cref="Errors"/>, or a <see cref="Refusal"/>.</summary>
internal sealed record PrinterOutcome(Guid? Id, Dictionary<string, string[]>? Errors, DomainRefusal? Refusal);
