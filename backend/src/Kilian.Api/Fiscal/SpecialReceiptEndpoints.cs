using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.Receipts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>The body of <c>POST /api/registers/{id}/special-receipts</c> (documentation type; the body is read by hand).</summary>
public sealed record SpecialReceiptInput(Guid? Id, string? Kind, string? Confirmation);

/// <summary>The answer to a recorded special receipt (contract <c>SpecialReceiptResult</c>): the receipt, its fiscal state after the short wait for the signature, and its automatic print.</summary>
public sealed record SpecialReceiptResult(Guid TransactionId, int Number, string Kind, TransactionFiscal Fiscal, ReceiptPrintRef ReceiptPrint, bool? EndedOutage);

/// <summary>
/// <c>recordSpecialReceipt</c> (feature 012, T060): a start, null or stop receipt of a register. The start receipt is recorded by <see cref="SpecialReceiptRecorder"/>, signed through the queue and
/// printed automatically; the request waits for the signature (at most the 3 s of FR-021) so the answer normally carries the signed state. The null and the stop receipt are answered with
/// 400 <c>kind: notSupported</c> until their stories (US5, US7) are built, after the register's own refusals. Permissions: <c>pos.sell</c> for the endpoint, <c>fiscal.manage</c> for
/// <c>start</c> and <c>stop</c>.
/// </summary>
public static class SpecialReceiptEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.Fiscal";

    public static IEndpointRouteBuilder MapSpecialReceipts(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/registers/{id:guid}/special-receipts", Record)
            .WithName("recordSpecialReceipt")
            .WithSummary("Start, null or stop receipt; signed and printed in the same request")
            .Produces<SpecialReceiptResult>(StatusCodes.Status201Created)
            .Produces<SpecialReceiptResult>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<FiscalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(SpecialReceiptInput)))
            .RequireAuthorization(Permissions.PosSell);

        return endpoints;
    }

    private static async Task<IResult> Record(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        IAuthorizationService authorization,
        ReceiptPrintService prints,
        TimeProvider time,
        ShopClock clock,
        ILoggerFactory loggers,
        FiscalNotifier fiscal,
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
        var transactionId = Guid.TryParse(JsonBody.GetString(root, "id"), out var parsed) ? parsed : Guid.Empty;
        if (transactionId == Guid.Empty)
        {
            errors["id"] = ["required"];
        }

        var kind = JsonBody.GetString(root, "kind");
        if (kind is null)
        {
            errors["kind"] = ["required"];
        }
        else if (kind is not ("start" or "null" or "stop"))
        {
            errors["kind"] = ["invalidValue"];
        }

        foreach (var name in JsonBody.Unknown(root, "id", "kind", "confirmation"))
        {
            errors[name] = ["unknownProperty"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // `start` and `stop` are fiscal administration; the null receipt is a till operation.
        if ((kind is "start" or "stop") && !(await authorization.AuthorizeAsync(context.User, null, Permissions.FiscalManage)).Succeeded)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }

        if (!await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = kind switch
        {
            "null" => await SpecialReceiptRecorder.RecordNullAsync(id, transactionId, actor, db, time, clock, logger, fiscal, cancellationToken),
            "stop" => await SpecialReceiptRecorder.RecordStopAsync(id, transactionId, JsonBody.GetString(root, "confirmation"), actor, db, time, clock, logger, fiscal, cancellationToken),
            _ => await SpecialReceiptRecorder.RecordStartAsync(id, transactionId, actor, db, time, clock, logger, fiscal, cancellationToken),
        };
        if (outcome.Refusal is { } refusal)
        {
            return refusal;
        }

        var recordedAt = await db.RegisterTransactions.AsNoTracking().Where(t => t.Id == outcome.TransactionId).Select(t => t.RecordedAt).FirstAsync(cancellationToken);
        await prints.WaitForSignatureAsync(outcome.TransactionId!.Value, recordedAt, cancellationToken);

        var number = await db.RegisterTransactions.AsNoTracking().Where(t => t.Id == outcome.TransactionId).Select(t => t.Number).FirstAsync(cancellationToken);
        var receipt = await db.FiscalReceipts.AsNoTracking().FirstAsync(f => f.TransactionId == outcome.TransactionId, cancellationToken);
        var print = await db.ReceiptPrints.AsNoTracking().Where(p => p.TransactionId == outcome.TransactionId && p.Automatic)
            .OrderBy(p => p.RequestedAt).ThenBy(p => p.Id).FirstAsync(cancellationToken);
        // The null receipt reports whether its signature ended an outage (research R6); other kinds leave the member out.
        bool? endedOutage = kind == "null"
            ? await db.FiscalOutages.AsNoTracking().AnyAsync(o => o.EndedByTransactionId == outcome.TransactionId, cancellationToken)
            : null;
        var result = new SpecialReceiptResult(outcome.TransactionId.Value, number, kind!, TransactionFiscal.From(receipt), ReceiptPrintRef.From(print), endedOutage);
        return outcome.Created
            ? Results.Created($"/api/registers/{id}/special-receipts/{result.TransactionId}", result)
            : Results.Ok(result);
    }
}
