using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Kilian.Api.Pos;

/// <summary>
/// The 409 refusals of the point of sale (contract <c>PosRefusal</c>, data-model "Refusal codes"): a problem body whose <c>code</c> names
/// the reason and whose other members carry the details (<c>date</c>, <c>available</c>, <c>article</c>, ...). Same shape as the
/// <c>MovementRefusal</c> of feature 005.
/// </summary>
public static class PosRefusal
{
    /// <summary>The register is inactive.</summary>
    public const string RegisterInactive = "registerInactive";

    /// <summary>Today's day is closed.</summary>
    public const string DayClosed = "dayClosed";

    /// <summary>An earlier day is still open; <c>date</c> names it.</summary>
    public const string DayNotClosed = "dayNotClosed";

    /// <summary>A closing was requested without an open day.</summary>
    public const string NoOpenDay = "noOpenDay";

    /// <summary>An article of the basket is inactive; <c>article</c> names it.</summary>
    public const string ArticleInactive = "articleInactive";

    /// <summary>An article of the basket was deleted.</summary>
    public const string ArticleDeleted = "articleDeleted";

    /// <summary>The balance would fall below 0,00; <c>available</c> is the balance.</summary>
    public const string InsufficientCash = "insufficientCash";

    /// <summary>The sale was cancelled before; <c>cancellation</c> names the cancellation.</summary>
    public const string AlreadyCancelled = "alreadyCancelled";

    /// <summary>The transaction is a cancellation and cannot be cancelled.</summary>
    public const string IsCancellation = "isCancellation";

    /// <summary>The transaction is not a sale.</summary>
    public const string NotASale = "notASale";

    /// <summary>The stock location of the register is inactive (cancellation of an old sale); <c>location</c> names it.</summary>
    public const string LocationInactive = "locationInactive";

    /// <summary>The counted cash differs from the balance; <c>expected</c>, <c>counted</c>, <c>difference</c>.</summary>
    public const string CountMismatch = "countMismatch";

    /// <summary>A transaction was recorded since the closing screen was opened; <c>overview</c> holds the current figures.</summary>
    public const string LastNumberChanged = "lastNumberChanged";

    /// <summary>The day cannot be reopened (not today, not closed, or not the latest day).</summary>
    public const string NotReopenable = "notReopenable";

    /// <summary>The client id is used by a transaction of another register.</summary>
    public const string IdConflict = "idConflict";

    /// <summary>A 409 refusal with <paramref name="code"/> and optional members.</summary>
    public static IResult Of(string code, IReadOnlyDictionary<string, object?>? members = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in members ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: extensions);
    }

    /// <summary>The code of a refusal result, or <c>null</c> when the result is not a 409 refusal of this kind.</summary>
    public static string? CodeOf(IResult result) =>
        result is ProblemHttpResult { ProblemDetails.Extensions: var extensions }
        && extensions.TryGetValue("code", out var code)
            ? code?.ToString()
            : null;
}
