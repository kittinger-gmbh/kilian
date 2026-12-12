using Microsoft.AspNetCore.Http;

namespace Kilian.Api.Hosting;

/// <summary>What kind of problem answer a <see cref="DomainRefusal"/> becomes at the endpoint.</summary>
public enum RefusalKind
{
    /// <summary>404 problem without body members.</summary>
    NotFound,

    /// <summary>409 problem whose <c>code</c> names the reason and whose other members carry the details.</summary>
    Conflict,

    /// <summary>400 validation problem with field errors.</summary>
    Validation,

    /// <summary>412 problem without body members: the <c>If-Match</c> ETag is no longer the current version.</summary>
    PreconditionFailed,
}

/// <summary>
/// A refusal of domain code (recorder, ledger, service): data only, no HTTP. The endpoint turns it into the problem answer with
/// <see cref="ToResult"/>, so domain classes never return <c>IResult</c>.
/// </summary>
public sealed record DomainRefusal(
    RefusalKind Kind,
    string? Code = null,
    IReadOnlyDictionary<string, object?>? Members = null,
    IReadOnlyDictionary<string, string[]>? Errors = null)
{
    /// <summary>The 404 refusal.</summary>
    public static DomainRefusal NotFound() => new(RefusalKind.NotFound);

    /// <summary>A 409 refusal with <paramref name="code"/> and optional members.</summary>
    public static DomainRefusal Conflict(string code, IReadOnlyDictionary<string, object?>? members = null) => new(RefusalKind.Conflict, code, members);

    /// <summary>A 400 validation refusal with field errors.</summary>
    public static DomainRefusal Validation(IReadOnlyDictionary<string, string[]> errors) => new(RefusalKind.Validation, Errors: errors);

    /// <summary>The 412 refusal.</summary>
    public static DomainRefusal PreconditionFailed() => new(RefusalKind.PreconditionFailed);

    /// <summary>The problem answer of this refusal.</summary>
    public IResult ToResult()
    {
        switch (Kind)
        {
            case RefusalKind.NotFound:
                return Preconditions.NotFound();
            case RefusalKind.PreconditionFailed:
                return Preconditions.PreconditionFailed();
            case RefusalKind.Validation:
                return Results.ValidationProblem(Errors!.ToDictionary(e => e.Key, e => e.Value));
            default:
                var extensions = new Dictionary<string, object?> { ["code"] = Code };
                foreach (var (key, value) in Members ?? new Dictionary<string, object?>())
                {
                    extensions[key] = value;
                }

                return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: extensions);
        }
    }
}
