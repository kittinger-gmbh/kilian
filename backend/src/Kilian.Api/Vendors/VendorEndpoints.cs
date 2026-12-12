using System.Security.Claims;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Vendors;

/// <summary>Vendor endpoints (research R4, R5, R7, R9, R11). Later stories add get, update, active, delete and history.</summary>
public static class VendorEndpoints
{
    public const int MaxBodyBytes = JsonBody.MaxBytes;

    private const string ProblemJson = "application/problem+json";

    public static IEndpointRouteBuilder MapVendors(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/vendors");

        group.MapGet("/", ListVendors)
            .WithName("listVendors")
            .WithSummary("All vendors, active and deactivated, sorted by name ignoring capitalisation")
            .Produces<VendorResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.VendorsView);

        // The body is read by hand (see POST /api/client-errors): a typed body parameter would add a content-type route
        // constraint, so the "/api/{**path}" fallback would answer 404 instead of 415.
        group.MapPost("/", CreateVendor)
            .WithName("createVendor")
            .WithSummary("Add a vendor (active)")
            .Produces<VendorResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(VendorInput)))
            .RequireAuthorization(Permissions.VendorsManage);

        group.MapGet("/{id:guid}", GetVendor)
            .WithName("getVendor")
            .WithSummary("One vendor with when (and, for Admins, by whom) it was created and last changed")
            .Produces<VendorDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.VendorsView);

        group.MapPut("/{id:guid}", UpdateVendor)
            .WithName("updateVendor")
            .WithSummary("Change name and calculation factor (isActive is unchanged)")
            .Produces<VendorResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(VendorInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.VendorsManage);

        group.MapPut("/{id:guid}/active", SetVendorActive)
            .WithName("setVendorActive")
            .WithSummary("Deactivate (`false`) or reactivate (`true`) a vendor; name and factor are unchanged")
            .Produces<VendorResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(VendorActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.VendorsManage);

        group.MapDelete("/{id:guid}", DeleteVendor)
            .WithName("deleteVendor")
            .WithSummary("Permanently delete a vendor without associated articles")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.VendorsManage);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.Vendor, id, db, cancellationToken))
            .WithName("getVendorHistory")
            .WithSummary("All history entries of a vendor, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.VendorsManage);

        return endpoints;
    }

    private static async Task<IResult> GetVendor(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var vendor = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (vendor is null)
        {
            return Preconditions.NotFound();
        }

        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.VendorsManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Vendor, id, showActor, cancellationToken);

        var activeArticles = await CountActiveArticles(db, id, cancellationToken);
        var body = VendorDetails.From(VendorResponse.From(vendor, activeArticles), created, lastChanged);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static Task<IResult> UpdateVendor(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken) =>
        ResourceUpdatePipeline.UpdateAsync(context, db, time, loggers, id, Spec(db, id), new UpdateSteps<Vendor, VendorInput>
        {
            Read = ReadInputAsync,
            Validate = input => input.Validate(),
            Apply = (vendor, input) =>
            {
                var before = Snapshot(vendor);
                vendor.Name = input.TrimmedName!;
                vendor.CalculationFactor = input.CalculationFactor!.Value;
                return VendorHistory.Changed(before, vendor);
            },
            Conflict = async (_, vendor, input, ct) =>
                await db.Vendors.AnyAsync(v => v.Id != id && v.Name == input.TrimmedName, ct) ? DuplicateName() : null,
            OnUniqueViolation = DuplicateName,
        }, cancellationToken);

    private static Task<IResult> SetVendorActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken) =>
        ResourceUpdatePipeline.SetActiveAsync(context, db, time, loggers, id, Spec(db, id), new ActiveSteps<Vendor>
        {
            IsActive = vendor => vendor.IsActive,
            Apply = (vendor, isActive) =>
            {
                var before = Snapshot(vendor);
                vendor.IsActive = isActive;
                return isActive ? VendorHistory.Reactivated(before, vendor) : VendorHistory.Deactivated(before, vendor);
            },
        }, cancellationToken);

    private static Task<IResult> DeleteVendor(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken) =>
        ResourceUpdatePipeline.DeleteAsync(context, db, time, loggers, id, Spec(db, id), new DeleteSteps<Vendor>
        {
            // Research R8, R9: a vendor with articles of any status is refused before it is removed. The foreign key of the
            // articles is the backstop (OnForeignKey). A vendor in any delivery (data-model.md) is refused the same way.
            Refuse = async (_, logger, _, ct) =>
            {
                var articles = await db.Articles.AsNoTracking().CountAsync(a => a.VendorId == id, ct);
                if (articles > 0)
                {
                    return HasArticles(logger, id, articles);
                }

                var movements = await db.StockMovements.AsNoTracking().CountAsync(m => m.VendorId == id, ct);
                return movements > 0 ? HasStockMovements(logger, id, movements) : null;
            },
            Deleted = VendorHistory.Deleted,
            // An article or a delivery was created between the count and the delete: the foreign key refuses the delete and
            // nothing is written.
            OnForeignKey = async (_, logger, ct) =>
            {
                var count = await db.Articles.AsNoTracking().CountAsync(a => a.VendorId == id, ct);
                if (count > 0)
                {
                    return HasArticles(logger, id, count);
                }

                var deliveries = await db.StockMovements.AsNoTracking().CountAsync(m => m.VendorId == id, ct);
                return deliveries == 0 ? null : HasStockMovements(logger, id, deliveries);
            },
        }, cancellationToken);

    private static ResourceSpec<Vendor> Spec(KilianDbContext db, Guid id) => new()
    {
        EntityType = HistoryEntityType.Vendor,
        LogCategory = "Kilian.Api.Vendors",
        Load = (_, _, ct) => db.Vendors.FirstOrDefaultAsync(v => v.Id == id, ct),
        Exists = (_, _, ct) => db.Vendors.AsNoTracking().AnyAsync(v => v.Id == id, ct),
        RowVersion = vendor => vendor.RowVersion,
        Respond = async (vendor, ct) => Results.Ok(VendorResponse.From(vendor, await CountActiveArticles(db, id, ct))),
        Log = (logger, vendorId, vendorEvent) => logger.LogInformation("Vendor {VendorId} {Event}", vendorId, vendorEvent),
    };

    private static Vendor Snapshot(Vendor vendor) =>
        new() { Id = vendor.Id, Name = vendor.Name, CalculationFactor = vendor.CalculationFactor, IsActive = vendor.IsActive };

    private static async Task<IResult> ListVendors(KilianDbContext db, CancellationToken cancellationToken)
    {
        // Sorted in the database: the column collation is case-insensitive. The active article counts come with the same
        // statement (research R9): one count per vendor, served by the (VendorId, IsActive) index, no request per vendor.
        var rows = await db.Vendors.AsNoTracking()
            .OrderBy(v => v.Name)
            .Select(v => new { Vendor = v, ActiveArticles = db.Articles.Count(a => a.VendorId == v.Id && a.IsActive) })
            .ToListAsync(cancellationToken);
        return Results.Ok(rows.Select(row => VendorResponse.From(row.Vendor, row.ActiveArticles)));
    }

    private static async Task<IResult> CreateVendor(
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

        var input = await ReadInputAsync(request, cancellationToken);
        if (input is null)
        {
            return JsonBody.InvalidBody();
        }

        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        if (await db.Vendors.AnyAsync(v => v.Name == name, cancellationToken))
        {
            return DuplicateName();
        }

        var vendor = new Vendor { Name = name, CalculationFactor = input.CalculationFactor!.Value };
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.Vendors.Add(vendor);
        HistoryWriter.Add(db, HistoryEntityType.Vendor, vendor.Id, HistoryEvent.Created, actor, time.GetUtcNow(), VendorHistory.Created(vendor));

        try
        {
            // One SaveChanges is one transaction: the vendor and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            return DuplicateName();
        }

        loggers.CreateLogger("Kilian.Api.Vendors").LogInformation("Vendor {VendorId} {Event}", vendor.Id, HistoryEvent.Created);

        // A new vendor has no articles yet.
        var body = VendorResponse.From(vendor, 0);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/vendors/{vendor.Id}", body);
    }

    private static IResult HasArticles(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Vendor {VendorId} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasArticles");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasArticles", ["count"] = count });
    }

    private static IResult HasStockMovements(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Vendor {VendorId} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasStockMovements");
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "hasStockMovements", ["count"] = count });
    }

    /// <summary>Active articles of one vendor (research R9); the list counts them in one grouped query instead.</summary>
    private static Task<int> CountActiveArticles(KilianDbContext db, Guid vendorId, CancellationToken cancellationToken) =>
        db.Articles.AsNoTracking().CountAsync(a => a.VendorId == vendorId && a.IsActive, cancellationToken);

    private static IResult DuplicateName() =>
        Results.ValidationProblem(
            new Dictionary<string, string[]> { ["name"] = ["duplicate"] },
            statusCode: StatusCodes.Status409Conflict);

    /// <summary>Returns <c>null</c> when the body is not a JSON object.</summary>
    private static async Task<VendorInput?> ReadInputAsync(HttpRequest request, CancellationToken cancellationToken) =>
        await JsonBody.ReadObjectAsync(request, cancellationToken) is { } root
            ? new VendorInput(JsonBody.GetString(root, "name"), JsonBody.GetDecimal(root, "calculationFactor"))
            : null;
}
