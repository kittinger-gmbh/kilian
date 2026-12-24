using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.ProceedsAccounts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.TaxRates;

/// <summary>Tax-rate endpoints (data-model.md, research R3 to R5). A tax rate's percentage never changes, so there is no update; only the RKSV category (feature 012) can be set later.</summary>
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

        group.MapPut("/{id:guid}/rksv-category", SetTaxRateRksvCategory)
            .WithName("setTaxRateRksvCategory")
            .WithSummary("Set or change the RKSV tax category of a tax rate (feature 012)")
            .Produces<TaxRateResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(RksvCategoryInput)), new IfMatchDocumentation())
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

        // The RKSV category is required once any register is in operation (feature 012, data-model.md "Changed: TaxRates").
        var input = TaxRateInput.From(root);
        var inOperation = await db.RegisterFiscalStates.AsNoTracking()
            .AnyAsync(s => s.Status >= RegisterFiscalStatus.InOperation, cancellationToken);
        var errors = input.Validate(requireRksvCategory: inOperation);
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

        var rate = new TaxRate { Percentage = percentage, RksvCategory = RksvCategories.Parse(input.RksvCategory) };
        db.TaxRates.Add(rate);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        HistoryWriter.Add(db, HistoryEntityType.TaxRate, rate.Id, HistoryEvent.Created, actor, time.GetUtcNow(), TaxRateHistory.Created(rate));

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

    private static Task<IResult> SetTaxRateActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken) =>
        ResourceUpdatePipeline.SetActiveAsync(context, db, time, loggers, id, Spec(db, id), new ActiveSteps<TaxRate>
        {
            IsActive = rate => rate.IsActive,
            Apply = (rate, isActive) =>
            {
                var before = new TaxRate { Id = rate.Id, Percentage = rate.Percentage, IsActive = rate.IsActive };
                rate.IsActive = isActive;
                return isActive ? TaxRateHistory.Reactivated(before, rate) : TaxRateHistory.Deactivated(before, rate);
            },
        }, cancellationToken);

    private static Task<IResult> SetTaxRateRksvCategory(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken) =>
        ResourceUpdatePipeline.UpdateAsync(context, db, time, loggers, id, Spec(db, id), new UpdateSteps<TaxRate, RksvCategoryInput>
        {
            Read = async (request, ct) => await JsonBody.ReadObjectAsync(request, ct) is { } root ? RksvCategoryInput.From(root) : null,
            Validate = _ => new Dictionary<string, string[]>(),

            // Once a register is in operation every rate needs a category (data-model.md "Changed: TaxRates"): clearing it is refused then.
            Check = async (_, _, input, ct) =>
            {
                var inOperation = await db.RegisterFiscalStates.AsNoTracking().AnyAsync(s => s.Status >= RegisterFiscalStatus.InOperation, ct);
                var errors = input.Validate(requireCategory: inOperation);
                return errors.Count > 0 ? Results.ValidationProblem(errors) : null;
            },
            Apply = (rate, input) =>
            {
                var category = RksvCategories.Parse(input.RksvCategory);
                if (rate.RksvCategory == category)
                {
                    return [];
                }

                var before = new TaxRate { Id = rate.Id, Percentage = rate.Percentage, IsActive = rate.IsActive, RksvCategory = rate.RksvCategory };
                rate.RksvCategory = category;
                return TaxRateHistory.RksvCategoryChanged(before, rate);
            },
        }, cancellationToken);

    private static Task<IResult> DeleteTaxRate(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken) =>
        ResourceUpdatePipeline.DeleteAsync(context, db, time, loggers, id, Spec(db, id), new DeleteSteps<TaxRate>
        {
            // Reference counts: accounts (003) and sale lines (010, FR-034); the foreign keys are the backstop (OnForeignKey).
            Refuse = async (_, logger, _, ct) =>
            {
                var references = await CountDeleteReferences(db, id, ct);
                return references > 0 ? InUse(logger, id, references) : null;
            },
            Deleted = TaxRateHistory.Deleted,
            // A reference (an account or a sale line) was created between the count and the delete.
            OnForeignKey = async (_, logger, ct) =>
            {
                var count = await CountDeleteReferences(db, id, ct);
                return count == 0 ? null : InUse(logger, id, count);
            },
        }, cancellationToken);

    private static ResourceSpec<TaxRate> Spec(KilianDbContext db, Guid id) => new()
    {
        EntityType = HistoryEntityType.TaxRate,
        LogCategory = LogCategory,
        Load = (_, _, ct) => db.TaxRates.FirstOrDefaultAsync(r => r.Id == id, ct),
        Exists = (_, _, ct) => db.TaxRates.AsNoTracking().AnyAsync(r => r.Id == id, ct),
        RowVersion = rate => rate.RowVersion,
        Respond = async (rate, ct) => Results.Ok(TaxRateResponse.From(rate, await CountAccounts(db, rate.Id, ct))),
        Log = (logger, rateId, rateEvent) => logger.LogInformation("TaxRate {Id} {Event}", rateId, rateEvent),
    };

    private static Task<int> CountAccounts(KilianDbContext db, Guid taxRateId, CancellationToken cancellationToken) =>
        db.ProceedsAccounts.AsNoTracking().CountAsync(a => a.TaxRateId == taxRateId, cancellationToken);

    /// <summary>What refuses the delete of a rate: the accounts using it and the sale lines (feature 010) that carry it.</summary>
    private static async Task<int> CountDeleteReferences(KilianDbContext db, Guid taxRateId, CancellationToken cancellationToken) =>
        await CountAccounts(db, taxRateId, cancellationToken)
        + await db.RegisterSaleLines.AsNoTracking().CountAsync(l => l.TaxRateId == taxRateId, cancellationToken);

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
