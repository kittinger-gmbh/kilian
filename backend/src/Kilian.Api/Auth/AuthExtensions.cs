using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.Auth;

public static class AuthExtensions
{
    /// <summary>
    /// Policy "authenticated and holding a role" (research R4). Every <c>/api</c> endpoint except <c>GET /api/me</c> must use it
    /// (directly or through a permission policy); accounts without a role get 403.
    /// </summary>
    public const string HasRolePolicy = "HasRole";

    /// <summary>
    /// Policy for the label connector's endpoints (research R7): an app-only token (no <c>scp</c> claim, <c>idtyp = app</c>) whose
    /// <c>roles</c> contain <see cref="Roles.LabelConnector"/>. A user token never satisfies it, and a connector token satisfies no user
    /// permission policy and not the fallback policy (deny by default in both directions).
    /// </summary>
    public const string LabelConnectorPolicy = "LabelConnector";

    /// <summary>
    /// Entra ID JWT bearer validation plus a fallback policy that requires an authenticated caller holding the
    /// <c>access_as_user</c> scope, so every endpoint is protected unless it opts out with <c>AllowAnonymous</c> (FR-002).
    /// </summary>
    public static IServiceCollection AddKilianAuth(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>>((options, authOptions) =>
            {
                var auth = authOptions.Value;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    NameClaimType = "name",
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
                if (auth.TryValidate(out _))
                {
                    // Signing keys come from the cached OIDC metadata document (refreshed automatically).
                    options.Authority = auth.Authority;
                    options.TokenValidationParameters.ValidIssuer = auth.Authority;
                    options.TokenValidationParameters.ValidAudience = auth.ClientId;
                }

                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        // A token without the API scope is treated like an invalid token: 401, not 403. The one exception is the label
                        // connector's app-only token, which carries the app role instead of the scope.
                        if (!HasRequiredScope(context.Principal) && !IsLabelConnector(context.Principal))
                        {
                            context.Fail("Missing required scope.");
                        }

                        return Task.CompletedTask;
                    },
                    OnForbidden = context => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden")
                        .ExecuteAsync(context.HttpContext),
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.Headers.WWWAuthenticate = "Bearer";
                        await Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized")
                            .ExecuteAsync(context.HttpContext);
                    },
                };
            });
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new ScopeRequirement(AuthOptions.ScopeName))
                .Build();
            options.AddPolicy(LabelConnectorPolicy, new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new LabelConnectorRequirement())
                .Build());
            options.AddPolicy(HasRolePolicy, PermissionPolicy(null));
            foreach (var permission in Permissions.All)
            {
                options.AddPolicy(permission, PermissionPolicy(permission));
            }
        });
        services.AddSingleton<IAuthorizationHandler, ScopeHandler>();
        services.AddSingleton<IAuthorizationHandler, LabelConnectorHandler>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        return services;
    }

    private static AuthorizationPolicy PermissionPolicy(string? permission) =>
        new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new ScopeRequirement(AuthOptions.ScopeName), new PermissionRequirement(permission))
            .Build();

    private static bool HasRequiredScope(ClaimsPrincipal? principal) =>
        principal?.FindAll("scp").Any(claim =>
            claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(AuthOptions.ScopeName)) == true;

    /// <summary>
    /// An app-only token: the <c>idtyp</c> claim is <c>app</c> (when present) and there is no <c>scp</c> claim and no user scope, and the
    /// <c>roles</c> contain <c>LabelConnector</c>.
    /// </summary>
    private static bool IsLabelConnector(ClaimsPrincipal? principal) =>
        principal is not null
        && !principal.HasClaim(claim => claim.Type == "scp")
        && !principal.HasClaim(claim => claim.Type == "idtyp" && claim.Value != "app")
        && principal.FindAll("roles").Any(claim => claim.Value == Roles.LabelConnector);

    private sealed class LabelConnectorRequirement : IAuthorizationRequirement;

    private sealed class LabelConnectorHandler : AuthorizationHandler<LabelConnectorRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, LabelConnectorRequirement requirement)
        {
            if (IsLabelConnector(context.User))
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class ScopeRequirement(string scope) : IAuthorizationRequirement
    {
        public string Scope { get; } = scope;
    }

    private sealed class ScopeHandler : AuthorizationHandler<ScopeRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ScopeRequirement requirement)
        {
            if (HasRequiredScope(context.User))
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }
}
