using System.Diagnostics;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Fiscal;

/// <summary>
/// The answer of <c>GET /api/fiscal/connection</c> (contract <c>FiscalConnection</c>; spec FR-047, FR-048): the status of the fiskaltrust cloud cashbox, the time and HTTP status
/// of its last check, and whether this answer ran an echo. It holds no secret.
/// </summary>
public sealed record FiscalConnectionResponse(string Status, DateTimeOffset? LastEchoAt, int? HttpStatus, bool Refreshed);

/// <summary>The status of the fiskaltrust connection, computed from the configuration and the stored outcome (research R26).</summary>
public static class FiscalConnectionView
{
    public const string NotConfigured = "notConfigured";
    public const string Unknown = "unknown";
    public const string Connected = "connected";
    public const string Unreachable = "unreachable";
    public const string CredentialsRejected = "credentialsRejected";

    /// <summary>The shortest time between two echoes of a refresh.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    /// <summary>The status name of a stored outcome; <c>null</c> (never checked) is <c>unknown</c>.</summary>
    public static string NameOf(FiscalConnectionOutcome? outcome) => outcome switch
    {
        FiscalConnectionOutcome.Ok => Connected,
        FiscalConnectionOutcome.Unreachable => Unreachable,
        FiscalConnectionOutcome.CredentialsRejected => CredentialsRejected,
        _ => Unknown,
    };

    /// <summary><c>notConfigured</c> while a value is missing (nothing is sent), otherwise the stored outcome.</summary>
    public static string StatusOf(FiscalCloudOptions options, FiscalConnectionState? state) =>
        options.IsConfigured ? NameOf(state?.Outcome) : NotConfigured;

    /// <summary>The answer for the stored state; <paramref name="refreshed"/> tells whether this call ran an echo.</summary>
    public static FiscalConnectionResponse Of(FiscalCloudOptions options, FiscalConnectionState? state, bool refreshed) =>
        new(
            StatusOf(options, state),
            options.IsConfigured ? state?.LastEchoAt : null,
            options.IsConfigured ? (int?)state?.HttpStatus : null,
            refreshed);

    /// <summary>The statuses that the admin list and the register tiles warn about (spec FR-048: notConfigured, unreachable, credentialsRejected).</summary>
    public static bool IsWarning(string status) => status is NotConfigured or Unreachable or CredentialsRejected;

    /// <summary>The single stored state, or <c>null</c> when the row is missing (a database that was not migrated).</summary>
    public static Task<FiscalConnectionState?> ReadAsync(KilianDbContext db, CancellationToken cancellationToken) =>
        db.FiscalConnectionStates.AsNoTracking().FirstOrDefaultAsync(s => s.Id == FiscalConnectionState.SingleId, cancellationToken);
}

/// <summary>
/// <c>GET /api/fiscal/connection</c> (feature 012, T129; spec FR-047, FR-048; research R26): the status of the fiskaltrust cloud cashbox for the Admin. With
/// <c>refresh=true</c> one <c>echo</c> runs, at most once a minute (a call sooner answers the stored result with <c>refreshed: false</c>). The echo's outcome is stored
/// by <see cref="FiscalConnectionRecorder"/>. Nothing is returned or logged that is a secret.
/// </summary>
public static class FiscalConnectionEndpoints
{
    public static IEndpointRouteBuilder MapFiscalConnection(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/fiscal/connection", GetConnection)
            .WithName("getFiscalConnection")
            .WithSummary("The status of the fiskaltrust cloud cashbox; with refresh=true one echo, at most once a minute")
            .Produces<FiscalConnectionResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.FiscalManage);

        return endpoints;
    }

    private static async Task<IResult> GetConnection(
        [FromQuery] bool? refresh,
        KilianDbContext db,
        IOptions<FiscalCloudOptions> cloud,
        FiscalCloudClient client,
        FiscalConnectionRecorder recorder,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var options = cloud.Value;
        var now = time.GetUtcNow();
        var state = await FiscalConnectionView.ReadAsync(db, cancellationToken);
        var recentlyChecked = state?.LastEchoAt is { } last && now - last < FiscalConnectionView.RefreshInterval;
        if (refresh != true || !options.IsConfigured || recentlyChecked)
        {
            return Results.Ok(FiscalConnectionView.Of(options, state, refreshed: false));
        }

        var started = Stopwatch.GetTimestamp();
        FiscalConnectionOutcome outcome;
        int? httpStatus;
        try
        {
            var answer = await client.EchoAsync(cancellationToken);
            (outcome, httpStatus) = (FiscalConnectionOutcome.Ok, answer.StatusCode);
        }
        catch (FiscalCloudException exception)
        {
            // A rate limit or a refused request still answers: the cloud is reachable and accepted the credentials.
            outcome = exception.Kind switch
            {
                FiscalCloudErrorKind.CredentialsRejected => FiscalConnectionOutcome.CredentialsRejected,
                FiscalCloudErrorKind.Unreachable => FiscalConnectionOutcome.Unreachable,
                _ => FiscalConnectionOutcome.Ok,
            };
            httpStatus = exception.StatusCode;
        }

        var checkedAt = await recorder.RecordAsync(outcome, httpStatus, Stopwatch.GetElapsedTime(started), cancellationToken);
        return Results.Ok(new FiscalConnectionResponse(FiscalConnectionView.NameOf(outcome), checkedAt, httpStatus, Refreshed: true));
    }
}
