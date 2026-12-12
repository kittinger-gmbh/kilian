using System.Text.Json;
using Kilian.Api.Hosting;

namespace Kilian.Api.Articles;

/// <summary>
/// What an article write needs of the HTTP request, without the request itself: the <c>If-Match</c> header and the body, which is read only
/// after the existence and <c>If-Match</c> checks (research R7).
/// </summary>
internal sealed record ArticleRequest(string? IfMatch, bool JsonContentType, Func<CancellationToken, Task<JsonElement?>> ReadObject);

/// <summary>
/// The result of an article write: the article, the field conflicts (409, answered by the endpoint), or a <see cref="DomainRefusal"/>.
/// <paramref name="Changed"/> is <c>true</c> when the write was committed.
/// </summary>
internal sealed record ArticleOutcome(
    Article? Article,
    Dictionary<string, string[]>? Conflicts,
    DomainRefusal? Refusal = null,
    bool Changed = false);
