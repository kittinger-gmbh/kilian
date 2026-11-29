using Kilian.Api.Auth;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>
/// The card payment part of the register endpoints (<c>/api/pos/registers/{id}/...</c>; feature 013). US3 adds only the terminal the payment
/// screen uses; the card payment routes of US1 are added here later. Mapped from <see cref="SaleEndpoints.MapPos"/>.
/// </summary>
public static class CardPaymentEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/card-terminal", GetRegisterCardTerminal)
            .WithName("getRegisterCardTerminal")
            .WithSummary("The register's terminal summary for the payment screen (polled every 10 s); terminal null when none is assigned")
            .Produces<RegisterCardTerminalResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CardTerminalsView);
    }

    private static async Task<IResult> GetRegisterCardTerminal(
        Guid id,
        KilianDbContext db,
        CardTerminalStatusService statuses,
        CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (register is null)
        {
            return Preconditions.NotFound();
        }

        if (register.CardTerminalId is not { } terminalId)
        {
            return Results.Ok(new RegisterCardTerminalResponse(null));
        }

        var terminal = await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == terminalId, cancellationToken);
        if (terminal is null)
        {
            return Results.Ok(new RegisterCardTerminalResponse(null));
        }

        var status = await statuses.StatusAsync(terminal, cancellationToken);
        return Results.Ok(new RegisterCardTerminalResponse(CardTerminalResponses.Summary(terminal, status)));
    }
}

/// <summary>The body of <c>GET /api/pos/registers/{id}/card-terminal</c>: the summary, or <c>null</c> when no terminal is assigned.</summary>
public sealed record RegisterCardTerminalResponse(CardTerminalSummaryResponse? Terminal);
