using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.ProceedsAccounts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.TaxRates;

/// <summary>Tax-rate endpoints (data-model.md, research R3 to R5). A tax rate's percentage never changes, so there is no update.</summary>
public static class TaxRateEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.TaxRates";

    public static IEndpointRouteBuilder MapTaxRates(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/tax-rates");

        group.MapGet("/", ListTaxRates)
            .WithName("listTaxRates")
            .WithSummary("All tax rates, active and deactivated, highest percentage first")
            .Produces<TaxRateResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.TaxRatesView);

        group.MapPost("/", CreateTaxRate)
            .WithName("createTaxRate")
            .WithSummary("Add a tax rate (active)")
            .Produces<TaxRateResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(TaxRateInput)))
            .RequireAuthorization(Permissions.TaxRatesManage);

        group.MapGet("/{id:guid}", GetTaxRate)
            .WithName("getTaxRate")
            .WithSummary("One tax rate with when (and, for Admins, by whom) it was created and last changed, and the accounts using it")
            .Produces<TaxRateDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.TaxRatesView);

        // A tax rate's percentage never changes: there is no update. The "/api/{**path}" fallback matches every method and
        // would answer 404, so the refusal is mapped explicitly (and kept out of the contract).
        group.MapPut("/{id:guid}", (HttpContext context) =>
            {
                context.Response.Headers.Allow = "GET, DELETE";
                return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
            })
            .ExcludeFromDescription()
            .RequireAuthorization(Permissions.TaxRatesView);

        group.MapPut("/{id:guid}/active", SetTaxRateActive)
            .WithName("setTaxRateActive")
            .WithSummary("Deactivate (`false`) or reactivate (`true`) a tax rate")
            .Produces<TaxRateResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.TaxRatesManage);

        group.MapDelete("/{id:guid}", DeleteTaxRate)
            .WithName("deleteTaxRate")
            .WithSummary("Permanently delete a tax rate that no proceeds account uses")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.TaxRatesManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.TaxRate, id, db, cancellationToken))
            .WithName("getTaxRateHistory")
            .WithSummary("All history entries of a tax rate, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.TaxRatesManage);

        return endpoints;
    }

    private static async Task<IResult> ListTaxRates(KilianDbContext db, CancellationToken cancellationToken)
    {
        // One query: the account count is a correlated subquery; sorted in the database.
        var rows = await db.TaxRates.AsNoTracking()
            .OrderByDescending(r => r.Percentage)
            .Select(r => new { Rate = r, Count = db.ProceedsAccounts.Count(a => a.TaxRateId == r.Id) })
            .ToListAsync(cancellationToken);
        return Results.Ok(rows.Select(row => TaxRateResponse.From(row.Rate, row.Count)));
    }

    private static async Task<IResult> GetTaxRate(Guid id, HttpContext context, KilianDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var rate = await db.TaxRates.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rate is null)
        {
            return Preconditions.NotFound();
        }

        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.TaxRatesManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.TaxRate, id, showActor, cancellationToken);
        var accounts = await db.ProceedsAccounts.AsNoTracking()
            .Where(a => a.TaxRateId == id)
            .OrderBy(a => a.AccountNumber)
            .Select(a => new ProceedsAccountRef(a.Id, a.AccountNumber, a.Name, a.IsActive, a.AccountNumber >= 2000 && a.AccountNumber <= 2999 ? "asset" : "proceeds"))
            .ToListAsync(cancellationToken);

        var body = TaxRateDetails.From(TaxRateResponse.From(rate, accounts.Count), created, lastChanged, accounts);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> CreateTaxRate(
        HttpContext context,
        KilianDbContext db,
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

        var input = TaxRateInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // 20 and 20.00 are the same value; store it without trailing zeros.
        var percentage = input.Percentage!.Value / 1.000000000000000000000000000000m;
        var logger = loggers.CreateLogger(LogCategory);
        if (await db.TaxRates.AnyAsync(r => r.Percentage == percentage, cancellationToken))
        {
            return Duplicate(logger);
        }

        var rate = new TaxRate { Percentage = percentage };
        db.TaxRates.Add(rate);
        db.HistoryEntries.Add(NewEntry(context, loggers, time, rate.Id, HistoryEvent.Created, TaxRateHistory.Created(rate)));

        try
        {
            // One SaveChanges is one transaction: the rate and its history entry exist together or not at all.
            // The unique index is the backstop for a concurrent create of the same value.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            return Duplicate(logger);
        }

        logger.LogInformation("TaxRate {Id} {Event}", rate.Id, HistoryEvent.Created);

        var body = TaxRateResponse.From(rate, 0);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/tax-rates/{rate.Id}", body);
    }

    private static async Task<IResult> SetTaxRateActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var rate = await db.TaxRates.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        var request = context.Request;
        if (rate is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(request, rate.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        if (rate.IsActive == isActive)
        {
            // Nothing happened: no write, no history entry, same ETag.
            context.Response.Headers.ETag = ETags.Format(rate.RowVersion);
            return Results.Ok(TaxRateResponse.From(rate, await CountAccounts(db, id, cancellationToken)));
        }

        var before = new TaxRate { Id = rate.Id, Percentage = rate.Percentage, IsActive = rate.IsActive };
        rate.IsActive = isActive;
        var taxRateEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
        var changes = isActive ? TaxRateHistory.Reactivated(before, rate) : TaxRateHistory.Deactivated(before, rate);
        db.HistoryEntries.Add(NewEntry(context, loggers, time, rate.Id, taxRateEvent, changes));

        try
        {
            // One SaveChanges is one transaction: the row and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.TaxRates.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }

        loggers.CreateLogger(LogCategory).LogInformation("TaxRate {Id} {Event}", rate.Id, taxRateEvent);

        var body = TaxRateResponse.From(rate, await CountAccounts(db, id, cancellationToken));
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> DeleteTaxRate(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Same order as the active endpoint (research R4): existence, If-Match presence, If-Match value.
        var rate = await db.TaxRates.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rate is null)
        {
            return Preconditions.NotFound();
        }

        if (Preconditions.Check(context.Request, rate.RowVersion) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);

        // Reference counts: accounts (003) and sale lines (010, FR-034); the foreign keys are the backstop.
        var references = await CountDeleteReferences(db, id, cancellationToken);
        if (references > 0)
        {
            return InUse(logger, id, references);
        }

        db.HistoryEntries.Add(NewEntry(context, loggers, time, rate.Id, HistoryEvent.Deleted, TaxRateHistory.Deleted(rate)));
        db.TaxRates.Remove(rate);

        try
        {
            // One SaveChanges is one transaction: the delete and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.TaxRates.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();
        }
        catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
        {
            // A reference (an account or a sale line) was created between the count and the delete.
            db.ChangeTracker.Clear();
            var count = await CountDeleteReferences(db, id, cancellationToken);
            if (count == 0)
            {
                throw;
            }

            return InUse(logger, id, count);
        }

        logger.LogInformation("TaxRate {Id} {Event}", id, HistoryEvent.Deleted);

        return Results.NoContent();
    }

    private static Task<int> CountAccounts(KilianDbContext db, Guid taxRateId, CancellationToken cancellationToken) =>
        db.ProceedsAccounts.AsNoTracking().CountAsync(a => a.TaxRateId == taxRateId, cancellationToken);

    /// <summary>What refuses the delete of a rate: the accounts using it and the sale lines (feature 010) that carry it.</summary>
    private static async Task<int> CountDeleteReferences(KilianDbContext db, Guid taxRateId, CancellationToken cancellationToken) =>
        await CountAccounts(db, taxRateId, cancellationToken)
        + await db.RegisterSaleLines.AsNoTracking().CountAsync(l => l.TaxRateId == taxRateId, cancellationToken);

    private static HistoryEntry NewEntry(
        HttpContext context,
        ILoggerFactory loggers,
        TimeProvider time,
        Guid id,
        HistoryEvent historyEvent,
        IReadOnlyList<HistoryChange> changes)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        return new HistoryEntry
        {
            EntityType = HistoryEntityType.TaxRate,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
    }

    private static IResult Duplicate(ILogger logger)
    {
        logger.LogInformation("TaxRate {Event} refused, {Code}", HistoryEvent.Created, "duplicate");
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["percentage"] = ["duplicate"] },
            statusCode: StatusCodes.Status409Conflict);
    }

    private static IResult InUse(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("TaxRate {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "inUse");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "inUse", ["count"] = count });
    }
}
