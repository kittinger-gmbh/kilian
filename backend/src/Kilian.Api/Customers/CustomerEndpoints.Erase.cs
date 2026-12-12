using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Customers;

/// <summary>
/// Feature 015, US5 (FR-042–FR-045, FR-015): deactivate and reactivate, delete, anonymise and replace the card. The rules live in
/// <see cref="CustomerEraser"/> (also used by the retention sweep); these handlers do the HTTP part: the early <c>If-Match</c> check, the
/// body, and the answer. Every change is made under the customer row lock; a stale <c>If-Match</c> is checked again under it.
/// </summary>
public static partial class CustomerEndpoints
{
    private static void MapEraseRoutes(RouteGroupBuilder group)
    {
        group.MapGet("/retention-due", ListRetentionDue)
            .WithName("listCustomersDueForRetention")
            .WithSummary("Customers due for automatic anonymisation or deletion within 30 days (FR-046b)")
            .Produces<List<RetentionDueItem>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.CustomersManage);

        group.MapPut("/{id:guid}/active", SetCustomerActive)
            .WithName("setCustomerActive")
            .WithSummary("Deactivate or reactivate (FR-042); refused for anonymised customers")
            .Produces<CustomerDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CustomersEdit);

        group.MapDelete("/{id:guid}", DeleteCustomer)
            .WithName("deleteCustomer")
            .WithSummary("Delete a customer without linked sales, with its history (FR-043); the card number stays blocked")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CustomersEdit);

        group.MapPost("/{id:guid}/anonymise", AnonymiseCustomer)
            .WithName("anonymiseCustomer")
            .WithSummary("Wipe the personal data, also from the history; keep the record and its sales (FR-044, FR-045). Irreversible.")
            .Produces<CustomerDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CustomersManage);

        group.MapPut("/{id:guid}/card", ReplaceCustomerCard)
            .WithName("replaceCustomerCard")
            .WithSummary("Replace a lost card with a supplied or generated number; the old number stays blocked (FR-015)")
            .Produces<CustomerDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(CustomerCardInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CustomersManage);
    }

    /// <summary>The <c>ActiveInput</c> schema.</summary>
    public sealed record CustomerActiveInput(bool Active);

    /// <summary>The body of <c>PUT /api/customers/{id}/card</c>: a pre-printed number, or absent or <c>null</c> to generate one.</summary>
    public sealed record CustomerCardInput(string? CardNumber);

    /// <summary>
    /// The checks before the lock, in the order of the update: existence (404), <c>If-Match</c> missing (428) or stale (412 with the
    /// current state). Returns the refusal, or <c>null</c> with the row version the caller sent.
    /// </summary>
    private static async Task<(IResult? Refusal, byte[]? RowVersion)> EarlyCheck(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        var current = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (Preconditions.Check(request, current?.RowVersion) is { } early)
        {
            return (await StaleOr(early, current, request, db, ShowActor(context, loggers), context, cancellationToken), null);
        }

        ETags.ParseIfMatch(request.Headers.IfMatch.ToString(), out var rowVersion);
        return (null, rowVersion);
    }

    private static async Task<IResult> Answer(
        EraseResult result,
        Guid id,
        HistoryEvent historyEvent,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var showActor = ShowActor(context, loggers);
        switch (result.Status)
        {
            case EraseStatus.NotFound:
                return Preconditions.NotFound();
            case EraseStatus.Stale:
                return await StaleOr(Preconditions.PreconditionFailed(), result.Customer, context.Request, db, showActor, context, cancellationToken);
            case EraseStatus.Refused:
                return Refused(result.Code!);
        }

        loggers.CreateLogger(LogCategory).LogInformation("Customer {CustomerId} {Event}", id, historyEvent);
        context.Response.Headers.ETag = ETags.Format(result.Customer!.RowVersion);
        return Results.Ok(await CustomerQueries.ViewOf(db, result.Customer, result.Level, showActor, cancellationToken));
    }

    private static async Task<IResult> SetCustomerActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var (refusal, rowVersion) = await EarlyCheck(id, context, db, loggers, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        if (JsonBody.GetBoolean(root, "active") is not { } active)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["active"] = ["required"] });
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var result = await CustomerEraser.SetActiveAsync(db, time, id, active, actor, rowVersion, cancellationToken);
        return await Answer(result, id, active ? HistoryEvent.Reactivated : HistoryEvent.Deactivated, context, db, loggers, cancellationToken);
    }

    private static async Task<IResult> DeleteCustomer(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var (refusal, rowVersion) = await EarlyCheck(id, context, db, loggers, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var result = await CustomerEraser.DeleteAsync(db, id, rowVersion, cancellationToken);
        if (result.Status != EraseStatus.Done)
        {
            return await Answer(result, id, HistoryEvent.Deleted, context, db, loggers, cancellationToken);
        }

        loggers.CreateLogger(LogCategory).LogInformation("Customer {CustomerId} {Event}", id, HistoryEvent.Deleted);
        return Results.NoContent();
    }

    private static async Task<IResult> AnonymiseCustomer(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var (refusal, rowVersion) = await EarlyCheck(id, context, db, loggers, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var result = await CustomerEraser.AnonymiseAsync(db, time, id, actor, rowVersion, cancellationToken);
        return await Answer(result, id, HistoryEvent.Anonymised, context, db, loggers, cancellationToken);
    }

    private static async Task<IResult> ReplaceCustomerCard(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var (refusal, rowVersion) = await EarlyCheck(id, context, db, loggers, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        string? supplied = null;
        if (JsonBody.GetString(root, "cardNumber")?.Trim() is { Length: > 0 } typed)
        {
            var validated = CustomerCards.Validate(typed);
            if (validated.Error is { } error)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["cardNumber"] = [error] });
            }

            supplied = validated.Ean;
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var result = await CustomerEraser.ReplaceCardAsync(db, time, id, supplied, actor, rowVersion, cancellationToken);
        return await Answer(result, id, HistoryEvent.CardReplaced, context, db, loggers, cancellationToken);
    }

    private static async Task<IResult> ListRetentionDue(KilianDbContext db, TimeProvider time, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var today = CustomerRetention.ViennaDate(time.GetUtcNow());
        var rows = await CustomerRetention.DueOnOrBefore(db.Customers.AsNoTracking(), today.AddDays(CustomerRetention.WindowDays))
            .Select(c => new { Customer = c, HasSales = db.RegisterTransactions.Any(t => t.CustomerId == c.Id) })
            .ToListAsync(cancellationToken);
        var levelIds = rows.Where(r => r.Customer.DiscountLevelId is not null).Select(r => r.Customer.DiscountLevelId!.Value).Distinct().ToList();
        var levels = levelIds.Count == 0
            ? new Dictionary<Guid, DiscountLevel>()
            : await db.DiscountLevels.AsNoTracking().Where(l => levelIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
        var items = rows
            .Select(r => new RetentionDueItem(
                CustomerSummary.From(r.Customer, r.Customer.DiscountLevelId is { } levelId && levels.TryGetValue(levelId, out var level) ? level : null),
                CustomerRetention.DueOn(r.Customer.LastSaleAt, r.Customer.CreatedAt),
                r.HasSales ? "anonymise" : "delete",
                r.Customer.LastSaleAt))
            .Where(i => CustomerRetention.IsInWindow(i.DueOn, today))
            .OrderBy(i => i.DueOn)
            .ThenBy(i => i.Customer.Number)
            .ToList();
        loggers.CreateLogger(LogCategory).LogInformation("Customer {Action} {Count}", "RetentionDue", items.Count);
        return Results.Ok(items);
    }
}

/// <summary>One row of <c>GET /api/customers/retention-due</c>: the customer, the due date, what the sweep will do (<c>anonymise</c> or <c>delete</c>) and the last sale (the "Letzter Verkauf" column).</summary>
public sealed record RetentionDueItem(CustomerSummary Customer, DateOnly DueOn, string Action, DateTimeOffset? LastSaleAt);
