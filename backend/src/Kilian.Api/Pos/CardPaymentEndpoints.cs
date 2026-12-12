using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>
/// The card payment part of the register endpoints (<c>/api/pos/registers/{id}/...</c>; feature 013): the terminal summary the payment screen
/// uses, starting a card payment (<c>startCardPayment</c>, the sale stays on the server, research R5) and following it
/// (<c>getCurrentCardPayment</c>, polled every second). Mapped from <see cref="SaleEndpoints.MapPos"/>.
/// </summary>
public static class CardPaymentEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const int MaxBodyBytes = 64 * 1024;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/{id:guid}/card-payment", StartCardPayment)
            .WithName("startCardPayment")
            .WithSummary("Check the sale, keep it on the server and send the open amount to the terminal (idempotent by sale id)")
            .Produces<CardPaymentResponse>(StatusCodes.Status201Created)
            .Produces<CardPaymentResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CardPaymentStart)))
            .RequireAuthorization(Permissions.PosSell);

        group.MapGet("/{id:guid}/card-payment", GetCurrentCardPayment)
            .WithName("getCurrentCardPayment")
            .WithSummary("The register's active card payment, or the latest one that ended in the last 10 minutes; 204 when there is none")
            .Produces<CardPaymentResponse>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PosSell);

        group.MapDelete("/{id:guid}/card-payment", AbortCardPayment)
            .WithName("abortCardPayment")
            .WithSummary("Ask the terminal to abort the active payment (\"Zahlung abbrechen\"); the payment ends when SumUp confirms")
            .Produces<CardPaymentResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/{id:guid}/card-payments/{cardPaymentId:guid}/resolve", ResolveCardPayment)
            .WithName("resolveCardPayment")
            .WithSummary("Admin marks an unclear payment as failed after checking SumUp (a successful one is recorded instead)")
            .Produces<CardPaymentResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapGet("/{id:guid}/card-terminal", GetRegisterCardTerminal)
            .WithName("getRegisterCardTerminal")
            .WithSummary("The register's terminal summary for the payment screen (polled every 10 s); terminal null when none is assigned")
            .Produces<RegisterCardTerminalResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CardTerminalsView);
    }

    private static async Task<IResult> StartCardPayment(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        CardPaymentService service,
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

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        SaleInput? sale = null;
        if (root.TryGetProperty("sale", out var saleElement) && saleElement.ValueKind == JsonValueKind.Object)
        {
            var (input, shapeErrors) = SaleEndpoints.Read(saleElement, paymentMethodRequired: false);
            Merge(errors, shapeErrors);
            if (shapeErrors.Count == 0)
            {
                Merge(errors, SaleDocument.Validate(input));
            }

            sale = input;
        }
        else
        {
            errors["sale"] = ["required"];
        }

        var cashPart = JsonBody.GetDecimal(root, "cashPart");
        var given = JsonBody.GetDecimal(root, "given");
        if (errors.Count == 0)
        {
            foreach (var (field, codes) in CardPaymentService.ValidateCash(SaleRecorder.TotalOf(sale!), cashPart, given))
            {
                errors[field] = codes;
            }
        }
        else if (cashPart is null)
        {
            errors["cashPart"] = ["required"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await service.StartAsync(id, new CardPaymentStart(sale, cashPart, given), actor, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(loggers.CreateLogger(SaleLoggerName), id, code);
            }

            return refusal.ToResult();
        }

        var body = await CardPaymentResponse.BuildAsync(db, outcome.Payment!, time.GetUtcNow(), cancellationToken);
        return outcome.Created ? Results.Created($"/api/pos/registers/{id}/card-payment", body) : Results.Ok(body);
    }

    private static async Task<IResult> GetCurrentCardPayment(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        CardPaymentService service,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        if (await service.CurrentAsync(id, cancellationToken) is not { } payment)
        {
            return Results.NoContent();
        }

        context.Response.Headers.ETag = CardPaymentEtag.Of(payment);
        return Results.Ok(await CardPaymentResponse.BuildAsync(db, payment, time.GetUtcNow(), cancellationToken));
    }

    private static async Task<IResult> AbortCardPayment(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        CardPaymentService service,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        if (await service.ActiveAsync(id, cancellationToken) is not { } payment)
        {
            return PosRefusal.Of(PosRefusal.NoCardPayment);
        }

        if (CardPaymentEtag.Check(context.Request, payment) is { } precondition)
        {
            return precondition;
        }

        var outcome = await service.AbortAsync(payment, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(loggers.CreateLogger(SaleLoggerName), id, code);
            }

            return refusal.ToResult();
        }

        context.Response.Headers.ETag = CardPaymentEtag.Of(outcome.Payment!);
        return Results.Accepted(null, await CardPaymentResponse.BuildAsync(db, outcome.Payment!, time.GetUtcNow(), cancellationToken));
    }

    private static async Task<IResult> ResolveCardPayment(
        Guid id,
        Guid cardPaymentId,
        HttpContext context,
        KilianDbContext db,
        CardPaymentService service,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var payment = await db.CardPayments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == cardPaymentId && p.RegisterId == id, cancellationToken);
        if (payment is null)
        {
            return Preconditions.NotFound();
        }

        if (!service.CanResolve(payment))
        {
            return PosRefusal.Of(PosRefusal.NotUnclear);
        }

        if (CardPaymentEtag.Check(context.Request, payment) is { } precondition)
        {
            return precondition;
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await service.ResolveAsync(payment, actor, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(loggers.CreateLogger(SaleLoggerName), id, code);
            }

            return refusal.ToResult();
        }

        context.Response.Headers.ETag = CardPaymentEtag.Of(outcome.Payment!);
        return Results.Ok(await CardPaymentResponse.BuildAsync(db, outcome.Payment!, time.GetUtcNow(), cancellationToken));
    }

    private static void Merge(Dictionary<string, string[]> errors, IReadOnlyDictionary<string, string[]> sale)
    {
        foreach (var (field, codes) in sale)
        {
            errors["sale." + field] = codes;
        }
    }

    private const string SaleLoggerName = "Kilian.Api.Pos";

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
