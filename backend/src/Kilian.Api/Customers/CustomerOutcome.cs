using System.Text.Json;
using Kilian.Api.DiscountLevels;
using Kilian.Api.Hosting;

namespace Kilian.Api.Customers;

/// <summary>
/// What a customer write needs of the HTTP request, without the request itself: the <c>If-Match</c> header and the body, which is read only
/// after the checks that come first.
/// </summary>
internal sealed record CustomerRequest(string? IfMatch, bool JsonContentType, Func<CancellationToken, Task<JsonElement?>> ReadObject);

/// <summary>
/// The result of a customer write: the customer and its level when written, a <see cref="DomainRefusal"/>, or, for a stale <c>If-Match</c>,
/// <see cref="StaleBody"/> (the current state, answered with 412 by the endpoint). <paramref name="Retry"/> asks for another card number.
/// </summary>
internal sealed record CustomerOutcome(
    DomainRefusal? Refusal,
    Customer? Customer,
    DiscountLevel? Level,
    bool Retry = false,
    CustomerDetails? StaleBody = null);
