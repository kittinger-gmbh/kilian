namespace Kilian.Api.Hosting;

/// <summary>
/// The optimistic-concurrency checks shared by every mutating endpoint (research R4, R10), in this order:
/// the item exists (404), <c>If-Match</c> is present and not <c>*</c> (428), it is one well-formed ETag that matches the
/// current <c>rowversion</c> (412).
/// </summary>
public static class Preconditions
{
    /// <summary>
    /// Returns the refusal, or <c>null</c> when the request may proceed.
    /// <paramref name="currentRowVersion"/> is <c>null</c> when the item does not exist.
    /// </summary>
    public static IResult? Check(HttpRequest request, byte[]? currentRowVersion)
    {
        if (currentRowVersion is null)
        {
            return NotFound();
        }

        switch (ETags.ParseIfMatch(request.Headers.IfMatch.ToString(), out var expected))
        {
            case IfMatchResult.Missing:
                return Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired);
            case IfMatchResult.Malformed:
                return PreconditionFailed();
        }

        return currentRowVersion.AsSpan().SequenceEqual(expected) ? null : PreconditionFailed();
    }

    public static IResult NotFound() => Results.Problem(statusCode: StatusCodes.Status404NotFound);

    public static IResult PreconditionFailed() => Results.Problem(statusCode: StatusCodes.Status412PreconditionFailed);
}
