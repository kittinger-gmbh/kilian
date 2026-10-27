using Kilian.Api.Auth;

namespace Kilian.Api.Users;

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMe(this IEndpointRouteBuilder endpoints)
    {
        // The only /api route outside the role-gated group: any valid token is enough; users without a role are served too.
        endpoints.MapGet("/api/me", (HttpContext context, ILogger<CurrentUser> logger) => CurrentUser.From(context.User, logger))
            .WithName("getCurrentUser")
            .Produces<CurrentUser>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        return endpoints;
    }
}
