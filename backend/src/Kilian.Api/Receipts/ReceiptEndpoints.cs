using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Receipts;

/// <summary>The body of <c>POST …/receipt-prints</c> (documentation type; the body is read by hand): the client's id of the print, which makes a repeat idempotent.</summary>
public sealed record ReceiptPrintInput(Guid? PrintId);

/// <summary>The receipt endpoints of the point of sale (feature 012; <c>/api/pos/registers/{id}/...</c>). T059: the state of one print, polled by the status bar; T077: "Beleg drucken".</summary>
public static class ReceiptEndpoints
{
    /// <summary>Maps the receipt endpoints on the register group of the point of sale.</summary>
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/receipt-prints/{printId:guid}", GetPrint)
            .WithName("getReceiptPrint")
            .WithSummary("The state of one receipt print (automatic or \"Beleg drucken\"), polled by the status bar")
            .Produces<ReceiptPrintStateResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PosSell);

        group.MapPost("/{id:guid}/transactions/{transactionId:guid}/receipt-prints", PrintReceipt)
            .WithName("printReceipt")
            .WithSummary("\"Beleg drucken\": print the receipt of a transaction again (the first print is automatic, research R23)")
            .Produces<ReceiptPrintStateResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<FiscalRefusalBody>(StatusCodes.Status409Conflict, "application/problem+json")
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ReceiptPrintInput)))
            .RequireAuthorization(Permissions.PosSell);

        group.MapGet("/{id:guid}/transactions/{transactionId:guid}/receipt", GetReceiptImage)
            .WithName("getReceiptImage")
            .WithSummary("The receipt of a transaction as it was or would be printed as the original, a PNG 576 px wide")
            .Produces(StatusCodes.Status200OK, contentType: "image/png")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PosSell);
    }

    /// <summary>
    /// T078: the original rendering of the stored data (spec FR-024), so it is the same image after the company data or an article changed. A receipt that was
    /// handed out unsigned (<c>OutageReceiptAt</c>) is shown as it was printed, with the outage caption instead of a QR code. A transaction of another register,
    /// without fiscal receipt, or unknown is 404.
    /// </summary>
    private static async Task<IResult> GetReceiptImage(Guid id, Guid transactionId, KilianDbContext db, ShopClock clock, CancellationToken cancellationToken)
    {
        var outageReceiptAt = await (
            from t in db.RegisterTransactions.AsNoTracking()
            join f in db.FiscalReceipts.AsNoTracking() on t.Id equals f.TransactionId
            where t.Id == transactionId && t.RegisterId == id
            select new { f.OutageReceiptAt }).FirstOrDefaultAsync(cancellationToken);
        if (outageReceiptAt is null)
        {
            return Preconditions.NotFound();
        }

        var model = await ReceiptModelLoader.LoadAsync(db, clock, transactionId, ReceiptCopyKind.None, outageReceiptAt.OutageReceiptAt is not null, cancellationToken);
        if (model is null)
        {
            return Preconditions.NotFound();
        }

        return Results.File(PbmPng.ToPng(ReceiptRenderer.Render(model).ToPbm()), "image/png");
    }

    private static async Task<IResult> GetPrint(Guid id, Guid printId, KilianDbContext db, CancellationToken cancellationToken)
    {
        // A print of another register is 404, whatever it is.
        var print = await (
            from p in db.ReceiptPrints.AsNoTracking()
            join t in db.RegisterTransactions.AsNoTracking() on p.TransactionId equals t.Id
            where p.Id == printId && t.RegisterId == id
            select p).FirstOrDefaultAsync(cancellationToken);
        if (print is null)
        {
            return Preconditions.NotFound();
        }

        return await ReceiptPrintStateResponse.LoadAsync(db, print, null, cancellationToken) is { } state ? Results.Ok(state) : Preconditions.NotFound();
    }

    /// <summary>
    /// <c>printReceipt</c> ("Beleg drucken", T077): prints the receipt of a transaction again on the register's receipt printer and answers the outcome (see
    /// <see cref="ReceiptPrintService.PrintOnRequestAsync"/>). 400 for a missing <c>printId</c>, 404 for a transaction of another register (or without fiscal receipt), 409 <c>noReceiptPrinter</c>
    /// or <c>idConflict</c> (the <c>printId</c> belongs to another transaction).
    /// </summary>
    private static async Task<IResult> PrintReceipt(
        Guid id,
        Guid transactionId,
        HttpContext context,
        ReceiptPrintService prints,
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

        if (!Guid.TryParse(JsonBody.GetString(root, "printId"), out var printId) || printId == Guid.Empty)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["printId"] = ["required"] });
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var printed = await prints.PrintOnRequestAsync(id, transactionId, printId, actor, cancellationToken);
        if (printed.RefusalCode is { } code)
        {
            return Pos.PosRefusal.Of(code);
        }

        return printed.State is { } state ? Results.Ok(state) : Preconditions.NotFound();
    }
}
