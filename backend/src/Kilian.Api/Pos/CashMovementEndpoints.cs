using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>
/// <c>recordCashMovement</c> (US5, FR-035): a deposit or withdrawal of a register. Runs in the register's ledger (<see cref="RegisterLedger"/>):
/// the next number, the day rules and the balance (a withdrawal above it is <c>insufficientCash</c>) under the register and state locks,
/// idempotent by the client's id. Cash movements are not turnover and touch no stock.
/// </summary>
public static class CashMovementEndpoints
{
    private const string LoggerName = "Kilian.Api.Pos";
    private const int MaxBodyBytes = 16 * 1024;

    private sealed record Outcome(IResult? Refusal, Guid? TransactionId, bool Created, int Number = 0);

    /// <summary>Maps <c>POST /{id}/cash-movements</c> on the register group of the point of sale.</summary>
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/{id:guid}/cash-movements", Record)
            .WithName("recordCashMovement")
            .WithSummary("Record a deposit (Einlage) or withdrawal (Entnahme)")
            .Produces<RegisterTransactionDetails>(StatusCodes.Status201Created)
            .Produces<RegisterTransactionDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CashMovementInput)))
            .RequireAuthorization(Permissions.PosSell);

    private static async Task<IResult> Record(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = new CashMovementInput(
            Guid.TryParse(JsonBody.GetString(root, "id"), out var parsedId) ? parsedId : Guid.Empty,
            JsonBody.GetString(root, "kind"),
            JsonBody.GetDecimal(root, "amount"),
            JsonBody.GetString(root, "reason"));
        var errors = CashMovementDocument.Validate(input);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var kind = input.Kind == "deposit" ? TransactionKind.Deposit : TransactionKind.Withdrawal;
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            if (await RegisterLedger.LockAsync(db, id, cancellationToken) is not { } locked)
            {
                return new Outcome(Preconditions.NotFound(), null, false);
            }

            var (register, state) = (locked.Register, locked.State);
            var existing = await db.RegisterTransactions.AsNoTracking()
                .Where(t => t.Id == input.Id).Select(t => new { t.RegisterId, t.Kind }).FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
            {
                return existing.RegisterId == id && existing.Kind == kind
                    ? new Outcome(null, input.Id, false)
                    : new Outcome(PosRefusal.Of(PosRefusal.IdConflict), null, false);
            }

            if (!register.IsActive)
            {
                return new Outcome(PosRefusal.Of(PosRefusal.RegisterInactive), null, false);
            }

            var now = time.GetUtcNow();
            var day = await RegisterLedger.BeginDayAsync(db, state, now, clock, cancellationToken);
            if (day.Refusal is { } dayRefusal)
            {
                return new Outcome(dayRefusal, null, false);
            }

            var signed = kind == TransactionKind.Deposit ? input.Amount!.Value : -input.Amount!.Value;
            var booking = RegisterLedger.Book(state, signed, 0m);
            if (booking.Refusal is { } cashRefusal)
            {
                return new Outcome(cashRefusal, null, false);
            }

            db.RegisterTransactions.Add(new RegisterTransaction
            {
                Id = input.Id,
                RegisterId = id,
                Number = booking.Number,
                Kind = kind,
                DayId = day.Day!.Id,
                RecordedAt = now,
                RecordedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
                RecordedByName = actor.DisplayName,
                Amount = signed,
                BalanceAfter = booking.BalanceAfter,
                Reason = input.Reason!.Trim(),
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Outcome(null, input.Id, true, booking.Number);
        });

        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(logger, id, code);
            }

            return refusal;
        }

        if (outcome.Created)
        {
            PosLog.Transaction(logger, id, outcome.Number, kind);
        }

        var details = await RegisterTransactionDetails.LoadAsync(db, id, outcome.TransactionId!.Value, cancellationToken);
        return outcome.Created
            ? Results.Created($"/api/pos/registers/{id}/transactions/{details!.Id}", details)
            : Results.Ok(details);
    }
}
