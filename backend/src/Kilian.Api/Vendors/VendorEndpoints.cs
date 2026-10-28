using System.Security.Claims;
using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Vendors;

/// <summary>Vendor endpoints (research R4, R5, R7, R9, R11). Later stories add get, update, active, delete and history.</summary>
public static class VendorEndpoints
{
    public const int MaxBodyBytes = 16 * 1024;

    private const string ProblemJson = "application/problem+json";
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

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
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.VendorsManage);

        group.MapGet("/{id:guid}/history", GetVendorHistory)
            .WithName("getVendorHistory")
            .WithSummary("All history entries of a vendor, newest first")
            .Produces<VendorHistoryEntryResponse[]>()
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
            return NotFound();
        }

        // Uses the (VendorId, OccurredAt, Id) index: the oldest and the newest entry of this vendor.
        var entries = db.VendorHistoryEntries.AsNoTracking().Where(e => e.VendorId == id);
        var oldest = await entries.OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .Select(e => new { e.OccurredAt, e.ActorName }).FirstOrDefaultAsync(cancellationToken);
        var newest = await entries.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Select(e => new { e.OccurredAt, e.ActorName }).FirstOrDefaultAsync(cancellationToken);

        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.VendorsManage);

        // Every vendor has a Created entry; the fallback only guards against rows inserted behind the API's back.
        ChangeStamp Stamp(DateTimeOffset? at, string? by) => new(at ?? DateTimeOffset.UnixEpoch, showActor ? by : null);

        var body = VendorDetails.From(
            VendorResponse.From(vendor),
            Stamp(oldest?.OccurredAt, oldest?.ActorName),
            Stamp(newest?.OccurredAt, newest?.ActorName));
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> GetVendorHistory(Guid id, KilianDbContext db, CancellationToken cancellationToken)
    {
        // Works for deleted vendors too: entries have no foreign key and outlive the vendor.
        var rows = await db.VendorHistoryEntries.AsNoTracking()
            .Where(e => e.VendorId == id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return NotFound();
        }

        return Results.Ok(rows.Select(e => new VendorHistoryEntryResponse(
            e.Id,
            e.Event,
            e.OccurredAt,
            e.ActorName,
            JsonSerializer.Deserialize<List<VendorChange>>(e.Changes, HistoryJson) ?? [])));
    }

    private static async Task<IResult> UpdateVendor(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        var vendor = await db.Vendors.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (vendor is null)
        {
            return NotFound();
        }

        var request = context.Request;
        switch (ETags.ParseIfMatch(request.Headers.IfMatch.ToString(), out var expected))
        {
            case IfMatchResult.Missing:
                return Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired);
            case IfMatchResult.Malformed:
                return PreconditionFailed();
        }

        if (!vendor.RowVersion.AsSpan().SequenceEqual(expected))
        {
            return PreconditionFailed();
        }

        if (!request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var input = await ReadInputAsync(request, cancellationToken);
        if (input is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["invalidBody"] });
        }

        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var before = new Vendor { Id = vendor.Id, Name = vendor.Name, CalculationFactor = vendor.CalculationFactor, IsActive = vendor.IsActive };
        vendor.Name = name;
        vendor.CalculationFactor = input.CalculationFactor!.Value;
        var changes = VendorHistory.Changed(before, vendor);
        if (changes.Count == 0)
        {
            // Nothing happened: no write, no history entry, same ETag.
            context.Response.Headers.ETag = ETags.Format(vendor.RowVersion);
            return Results.Ok(VendorResponse.From(vendor));
        }

        if (await db.Vendors.AnyAsync(v => v.Id != id && v.Name == name, cancellationToken))
        {
            return DuplicateName();
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.VendorHistoryEntries.Add(new VendorHistoryEntry
        {
            VendorId = vendor.Id,
            Event = VendorEvent.Changed,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryJson),
        });

        try
        {
            // One SaveChanges is one transaction: the vendor row and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.Vendors.AsNoTracking().AnyAsync(v => v.Id == id, cancellationToken) ? PreconditionFailed() : NotFound();
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return DuplicateName();
        }

        loggers.CreateLogger("Kilian.Api.Vendors").LogInformation("Vendor {VendorId} {Event}", vendor.Id, VendorEvent.Changed);

        var body = VendorResponse.From(vendor);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> SetVendorActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Same order as UpdateVendor (research R4): existence, If-Match presence, If-Match value, then the body.
        var vendor = await db.Vendors.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (vendor is null)
        {
            return NotFound();
        }

        var request = context.Request;
        switch (ETags.ParseIfMatch(request.Headers.IfMatch.ToString(), out var expected))
        {
            case IfMatchResult.Missing:
                return Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired);
            case IfMatchResult.Malformed:
                return PreconditionFailed();
        }

        if (!vendor.RowVersion.AsSpan().SequenceEqual(expected))
        {
            return PreconditionFailed();
        }

        if (!request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (await ReadActiveInputAsync(request, cancellationToken) is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        if (vendor.IsActive == isActive)
        {
            // Nothing happened: no write, no history entry, same ETag.
            context.Response.Headers.ETag = ETags.Format(vendor.RowVersion);
            return Results.Ok(VendorResponse.From(vendor));
        }

        var before = new Vendor { Id = vendor.Id, Name = vendor.Name, CalculationFactor = vendor.CalculationFactor, IsActive = vendor.IsActive };
        vendor.IsActive = isActive;
        var vendorEvent = isActive ? VendorEvent.Reactivated : VendorEvent.Deactivated;
        var changes = isActive ? VendorHistory.Reactivated(before, vendor) : VendorHistory.Deactivated(before, vendor);

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.VendorHistoryEntries.Add(new VendorHistoryEntry
        {
            VendorId = vendor.Id,
            Event = vendorEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryJson),
        });

        try
        {
            // One SaveChanges is one transaction: the vendor row and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.Vendors.AsNoTracking().AnyAsync(v => v.Id == id, cancellationToken) ? PreconditionFailed() : NotFound();
        }

        loggers.CreateLogger("Kilian.Api.Vendors").LogInformation("Vendor {VendorId} {Event}", vendor.Id, vendorEvent);

        var body = VendorResponse.From(vendor);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> DeleteVendor(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Same order as UpdateVendor (research R4): existence, If-Match presence, If-Match value.
        var vendor = await db.Vendors.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (vendor is null)
        {
            return NotFound();
        }

        switch (ETags.ParseIfMatch(context.Request.Headers.IfMatch.ToString(), out var expected))
        {
            case IfMatchResult.Missing:
                return Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired);
            case IfMatchResult.Malformed:
                return PreconditionFailed();
        }

        if (!vendor.RowVersion.AsSpan().SequenceEqual(expected))
        {
            return PreconditionFailed();
        }

        // Research R8: further deletion rules (for example articles that reference the vendor) are checked here,
        // before the vendor is removed, and share the transaction of the SaveChanges below.

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.VendorHistoryEntries.Add(new VendorHistoryEntry
        {
            VendorId = vendor.Id,
            Event = VendorEvent.Deleted,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(VendorHistory.Deleted(vendor), HistoryJson),
        });
        db.Vendors.Remove(vendor);

        try
        {
            // One SaveChanges is one transaction: the delete and its history entry, guarded by the rowversion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await db.Vendors.AsNoTracking().AnyAsync(v => v.Id == id, cancellationToken) ? PreconditionFailed() : NotFound();
        }

        loggers.CreateLogger("Kilian.Api.Vendors").LogInformation("Vendor {VendorId} {Event}", id, VendorEvent.Deleted);

        return Results.NoContent();
    }

    /// <summary>Returns <c>isActive</c>, or <c>null</c> when the body is not a JSON object or the property is missing, null or not a boolean.</summary>
    private static async Task<bool?> ReadActiveInputAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            bool? isActive = null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("isActive") && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    isActive = property.Value.GetBoolean();
                }
            }

            return isActive;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult NotFound() => Results.Problem(statusCode: StatusCodes.Status404NotFound);

    private static IResult PreconditionFailed() => Results.Problem(statusCode: StatusCodes.Status412PreconditionFailed);

    private static async Task<IResult> ListVendors(KilianDbContext db, CancellationToken cancellationToken)
    {
        // Sorted in the database: the column collation is case-insensitive.
        var vendors = await db.Vendors.AsNoTracking().OrderBy(v => v.Name).ToListAsync(cancellationToken);
        return Results.Ok(vendors.Select(VendorResponse.From));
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
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var input = await ReadInputAsync(request, cancellationToken);
        if (input is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["invalidBody"] });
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
        db.VendorHistoryEntries.Add(new VendorHistoryEntry
        {
            VendorId = vendor.Id,
            Event = VendorEvent.Created,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(VendorHistory.Created(vendor), HistoryJson),
        });

        try
        {
            // One SaveChanges is one transaction: the vendor and its history entry exist together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return DuplicateName();
        }

        loggers.CreateLogger("Kilian.Api.Vendors").LogInformation("Vendor {VendorId} {Event}", vendor.Id, VendorEvent.Created);

        var body = VendorResponse.From(vendor);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/vendors/{vendor.Id}", body);
    }

    private static readonly JsonSerializerOptions HistoryJson = new(JsonSerializerDefaults.Web);

    private static IResult DuplicateName() =>
        Results.ValidationProblem(
            new Dictionary<string, string[]> { ["name"] = ["duplicate"] },
            statusCode: StatusCodes.Status409Conflict);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation };

    /// <summary>
    /// Reads the body leniently: unknown properties are ignored, and a property of the wrong JSON type counts as absent
    /// (so it is reported as <c>required</c>). Returns <c>null</c> when the body is not a JSON object.
    /// </summary>
    private static async Task<VendorInput?> ReadInputAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? name = null;
            decimal? factor = null;
            foreach (var property in root.EnumerateObject())
            {
                if (property.NameEquals("name") && property.Value.ValueKind == JsonValueKind.String)
                {
                    name = property.Value.GetString();
                }
                else if (property.NameEquals("calculationFactor") && property.Value.ValueKind == JsonValueKind.Number)
                {
                    // A number beyond the range of decimal is out of range, not missing.
                    factor = property.Value.TryGetDecimal(out var value) ? value : decimal.MaxValue;
                }
            }

            return new VendorInput(name, factor);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
