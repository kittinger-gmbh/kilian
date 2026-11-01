using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.StockLocations;
using Kilian.Api.Vendors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// Stock movement endpoints (<c>/api/stock-movements</c>, contracts/openapi.yaml, research R4, R6, R8). A draft is saved as a whole
/// document; the server writes only the differences and records them in the history, merged into the caller's open entry when it is
/// younger than 60 seconds. Every write runs in one transaction that first locks the movement, then the vendor, then the locations
/// that are chosen or changed (lock order: movement, vendor, articles, locations; see <see cref="MovementFinalizer"/>).
/// </summary>
public static class StockMovementEndpoints
{
    /// <summary>Request size limit of the movement bodies (research R4).</summary>
    public const int MaxBodyBytes = 512 * 1024;

    private const string ProblemJson = "application/problem+json";
    private const string LogCategory = "Kilian.Api.Stock";

    public static IEndpointRouteBuilder MapStockMovements(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/stock-movements");

        group.MapPost("/", CreateMovement)
            .WithName("createStockMovement")
            .WithSummary("Start a draft")
            .Produces<MovementResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(StockMovementCreate)))
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapGet("/{id:guid}", GetMovement)
            .WithName("getStockMovement")
            .WithSummary("One movement with its lines")
            .Produces<MovementResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.StockMovementsView);

        group.MapPut("/{id:guid}", SaveMovement)
            .WithName("saveStockMovement")
            .WithSummary("Autosave the whole draft")
            .Produces<MovementResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<MovementResponse>(StatusCodes.Status412PreconditionFailed)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(StockMovementDocument)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapDelete("/{id:guid}", DiscardMovement)
            .WithName("discardStockMovement")
            .WithSummary("Discard a draft")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<MovementResponse>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapPost("/{id:guid}/finalize", MovementFinalizer.Finalize)
            .WithName("finalizeStockMovement")
            .WithSummary("Book the draft into stock")
            .Produces<MovementResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .Produces<MovementResponse>(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.StockMovementsEdit);

        group.MapGet("/{id:guid}/history", (Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
                HistoryEndpoints.GetHistory(HistoryEntityType.StockMovement, id, db, cancellationToken))
            .WithName("getStockMovementHistory")
            .WithSummary("All history entries of a movement, newest first; also for discarded drafts")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.StockMovementsView);

        return endpoints;
    }

    // ------------------------------------------------------------------ refusals and preconditions shared with the finalizer

    /// <summary>409 <c>notDraft</c>: only drafts can be saved, discarded or finalized.</summary>
    internal static IResult NotDraft() => Refusal("notDraft");

    /// <summary>A 409 refusal with a <c>code</c> and optional members (contract <c>MovementRefusal</c>).</summary>
    internal static IResult Refusal(string code, IReadOnlyDictionary<string, object?>? members = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in members ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: extensions);
    }

    /// <summary>
    /// The 404, 428 and 412 refusals in this order (research R7) from a fresh read; <c>null</c> when the request may go on. A 412 carries
    /// the current movement as body so the client can show it (<c>MovementPreconditionFailed</c>).
    /// </summary>
    internal static async Task<IResult?> CheckPreconditions(HttpContext context, KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var rowVersion = await db.StockMovements.AsNoTracking().Where(m => m.Id == id).Select(m => m.RowVersion).FirstOrDefaultAsync(cancellationToken);
        return await WithCurrentMovement(context, db, id, Preconditions.Check(context.Request, rowVersion), cancellationToken);
    }

    /// <summary>Replaces a plain 412 by the 412 with the current movement; every other refusal stays as it is.</summary>
    internal static async Task<IResult?> WithCurrentMovement(HttpContext context, KilianDbContext db, Guid id, IResult? refusal, CancellationToken cancellationToken)
    {
        if (refusal is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status412PreconditionFailed })
        {
            return refusal;
        }

        db.ChangeTracker.Clear();
        if (await MovementResponse.ReadAsync(db, id, cancellationToken) is not { } current)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = current.Etag;
        return Results.Json(current, statusCode: StatusCodes.Status412PreconditionFailed);
    }

    /// <summary>The 200 answer: the movement as stored now, with its ETag header.</summary>
    internal static async Task<IResult> Ok(HttpContext context, KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        if (await MovementResponse.ReadAsync(db, id, cancellationToken) is not { } body)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    /// <summary>Loads the lines (with counts) and the delivery locations of a locked movement into the tracker.</summary>
    internal static async Task LoadChildren(KilianDbContext db, Guid id, CancellationToken cancellationToken)
    {
        await db.StockMovementLocations.Where(l => l.MovementId == id).LoadAsync(cancellationToken);
        await db.StockMovementLines.Where(l => l.MovementId == id).Include(l => l.Counts).LoadAsync(cancellationToken);
    }

    internal static HistoryEntry NewEntry(CurrentUser actor, DateTimeOffset now, Guid id, HistoryEvent historyEvent, IReadOnlyList<HistoryChange> changes) => new()
    {
        EntityType = HistoryEntityType.StockMovement,
        EntityId = id,
        Event = historyEvent,
        OccurredAt = now,
        ActorId = actor.Id,
        ActorName = actor.DisplayName,
        Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
    };

    // ------------------------------------------------------------------ read

    private static async Task<IResult> GetMovement(Guid id, HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        if (await MovementResponse.ReadAsync(db, id, cancellationToken) is not { } body)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    // ------------------------------------------------------------------ create

    private sealed record CreateOutcome(Guid? Id, Dictionary<string, string[]>? Conflicts);

    private static async Task<IResult> CreateMovement(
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

        if (MovementDocument.ParseType(root) is not { } type || !MovementDocument.IsSupported(type))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["type"] = [root.TryGetProperty("type", out _) ? "invalidValue" : "required"],
            });
        }

        var parsed = MovementDocument.Parse(root, type);
        if (!parsed.IsValid)
        {
            return Results.ValidationProblem(parsed.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        var document = parsed.Document;
        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var movement = new StockMovement
            {
                Type = type,
                Status = MovementStatus.Draft,
                ReasonId = ServerReason(type),
                CreatedAt = now,
                CreatedById = actor.Id,
                CreatedByName = actor.DisplayName,
                LastChangedAt = now,
                LastChangedById = actor.Id,
                LastChangedByName = actor.DisplayName,
            };

            var references = await CheckReferences(db, movement, document, cancellationToken);
            if (references.Conflicts.Count > 0)
            {
                return new CreateOutcome(null, references.Conflicts);
            }

            db.StockMovements.Add(movement);
            var diff = document.Diff(movement);
            await Apply(db, movement, document, diff, references.Names, cancellationToken);

            var header = MovementHistory.HeaderAfter(movement, document, references.Names);
            var changes = MovementHistory.Created(type, header, document.Lines, references.Names);
            db.HistoryEntries.Add(NewEntry(actor, now, movement.Id, HistoryEvent.Created, changes));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new CreateOutcome(movement.Id, null);
        });

        if (outcome.Conflicts is { } conflicts)
        {
            logger.LogInformation("Stock movement {Event} refused, {Code}", HistoryEvent.Created, DescribeConflicts(conflicts));
            return Results.ValidationProblem(conflicts, statusCode: StatusCodes.Status409Conflict);
        }

        db.ChangeTracker.Clear();
        var body = (await MovementResponse.ReadAsync(db, outcome.Id!.Value, cancellationToken))!;
        logger.LogInformation("Stock movement {Id} {Event}, number {Number}", body.Id, HistoryEvent.Created, body.Number);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/stock-movements/{body.Id}", body);
    }

    // ------------------------------------------------------------------ save

    private sealed record SaveOutcome(IResult? Refusal, Dictionary<string, string[]>? Conflicts = null);

    private static async Task<IResult> SaveMovement(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R7): existence, If-Match presence, If-Match value, state, then the body.
        if (await CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var stored = await db.StockMovements.AsNoTracking().Where(m => m.Id == id).Select(m => new { m.Type, m.Status }).FirstAsync(cancellationToken);
        if (stored.Status != MovementStatus.Draft)
        {
            return NotDraft();
        }

        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var parsed = MovementDocument.Parse(root, stored.Type);
        if (!parsed.IsValid)
        {
            return Results.ValidationProblem(parsed.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        var document = parsed.Document;
        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var movement = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (movement is null)
            {
                return new SaveOutcome(Preconditions.NotFound());
            }

            if (Preconditions.Check(request, movement.RowVersion) is { } stale)
            {
                return new SaveOutcome(stale);
            }

            if (movement.Status != MovementStatus.Draft)
            {
                return new SaveOutcome(NotDraft());
            }

            await LoadChildren(db, id, cancellationToken);
            var references = await CheckReferences(db, movement, document, cancellationToken);
            if (references.Conflicts.Count > 0)
            {
                return new SaveOutcome(null, references.Conflicts);
            }

            var diff = document.Diff(movement);
            var before = MovementHistory.HeaderOf(movement, references.Names);
            var after = MovementHistory.HeaderAfter(movement, document, references.Names);
            var changes = MovementHistory.Changed(movement.Type, before, after, diff, references.Names);

            await Apply(db, movement, document, diff, references.Names, cancellationToken);

            // Every save bumps the rowversion (so the next one needs the ETag it returned), also when nothing differs.
            db.Entry(movement).Property(m => m.LastChangedAt).IsModified = true;
            if (diff.HasChanges)
            {
                movement.LastChangedAt = now;
                movement.LastChangedById = actor.Id;
                movement.LastChangedByName = actor.DisplayName;
            }

            if (changes.Count > 0)
            {
                await RecordChange(db, id, actor, now, changes, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SaveOutcome(null);
        });

        if (outcome.Refusal is not null)
        {
            return await WithCurrentMovement(context, db, id, outcome.Refusal, cancellationToken) ?? outcome.Refusal;
        }

        if (outcome.Conflicts is { } conflicts)
        {
            logger.LogInformation("Stock movement {Event} refused, {Code}", HistoryEvent.Changed, DescribeConflicts(conflicts));
            return Results.ValidationProblem(conflicts, statusCode: StatusCodes.Status409Conflict);
        }

        logger.LogInformation("Stock movement {Id} {Event}", id, HistoryEvent.Changed);
        return await Ok(context, db, id, cancellationToken);
    }

    /// <summary>
    /// Adds the changes as a new <c>Changed</c> entry, or merges them into the person's open one (research R8). An entry that the merge
    /// leaves empty (everything is back at its old value) is removed.
    /// </summary>
    private static async Task RecordChange(
        KilianDbContext db,
        Guid id,
        CurrentUser actor,
        DateTimeOffset now,
        IReadOnlyList<HistoryChange> changes,
        CancellationToken cancellationToken)
    {
        var newest = await db.HistoryEntries
            .Where(e => e.EntityType == HistoryEntityType.StockMovement && e.EntityId == id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!MovementHistory.CanMerge(newest, actor.Id, now))
        {
            db.HistoryEntries.Add(NewEntry(actor, now, id, HistoryEvent.Changed, changes));
            return;
        }

        var existing = JsonSerializer.Deserialize<List<HistoryChange>>(newest!.Changes, HistoryEndpoints.Json) ?? [];
        var merged = MovementHistory.Merge(existing, changes);
        if (merged.Count == 0)
        {
            db.HistoryEntries.Remove(newest);
            return;
        }

        newest.Changes = JsonSerializer.Serialize(merged, HistoryEndpoints.Json);
        newest.OccurredAt = now;
    }

    // ------------------------------------------------------------------ discard

    private static async Task<IResult> DiscardMovement(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await CheckPreconditions(context, db, id, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var logger = loggers.CreateLogger(LogCategory);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var now = time.GetUtcNow();

        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var movement = await db.LockAsync<StockMovement>(id, cancellationToken);
            if (movement is null)
            {
                return Preconditions.NotFound();
            }

            if (Preconditions.Check(context.Request, movement.RowVersion) is { } stale)
            {
                return stale;
            }

            if (movement.Status != MovementStatus.Draft)
            {
                return NotDraft();
            }

            await LoadChildren(db, id, cancellationToken);
            var names = await LoadNames(
                db,
                [movement.VendorId],
                MovementLocationIds(movement).Concat(movement.Lines.SelectMany(l => l.Counts.Select(c => (Guid?)c.LocationId))),
                [movement.ReasonId],
                cancellationToken);

            // The history entries have no foreign key, so they stay; the lines and counts go with the movement (cascade).
            db.HistoryEntries.Add(NewEntry(actor, now, id, HistoryEvent.Deleted, MovementHistory.Deleted(movement, names)));
            db.StockMovements.Remove(movement);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });

        if (result is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status204NoContent })
        {
            return await WithCurrentMovement(context, db, id, result, cancellationToken) ?? result;
        }

        logger.LogInformation("Stock movement {Id} {Event}", id, HistoryEvent.Deleted);
        return result;
    }

    // ------------------------------------------------------------------ references and writes

    private sealed record References(Dictionary<string, string[]> Conflicts, MovementNames Names, Dictionary<Guid, string> ArticleNames);

    /// <summary>
    /// Checks the document against stored state inside the transaction (data-model "Validation codes", 409 field errors): a vendor or
    /// location that is chosen or changed exists and is active (read with an update lock, so a concurrent deactivation waits), the
    /// articles exist, and no line id belongs to another movement. A vendor or location that stays as it is may be inactive by now.
    /// Also loads the names the history needs.
    /// </summary>
    private static async Task<References> CheckReferences(KilianDbContext db, StockMovement movement, MovementDocument document, CancellationToken cancellationToken)
    {
        var conflicts = new Dictionary<string, string[]>();

        if (document.VendorId is { } vendorId && vendorId != movement.VendorId)
        {
            var vendor = await db.LockAsync<Vendor>(vendorId, cancellationToken);
            if (vendor is null)
            {
                conflicts["vendorId"] = ["notFound"];
            }
            else if (!vendor.IsActive)
            {
                conflicts["vendorId"] = ["inactive"];
            }
        }

        var storedLocations = movement.Locations.Select(l => l.LocationId).ToHashSet();
        var added = document.LocationIds.Where(id => !storedLocations.Contains(id)).Distinct().ToList();
        if (added.Count > 0)
        {
            var locked = await db.LockIdsAsync<StockLocation>(added, cancellationToken);
            if (locked.Count < added.Count)
            {
                conflicts["locationIds"] = ["notFound"];
            }
            else if (await db.StockLocations.AsNoTracking().AnyAsync(l => added.Contains(l.Id) && !l.IsActive, cancellationToken))
            {
                conflicts["locationIds"] = ["inactive"];
            }
        }

        // Transfers: a source or destination that is chosen or changed exists and is active (the same rule as for a delivery's locations).
        if (document.SourceLocationId is { } source && source != movement.SourceLocationId)
        {
            await CheckLocation(db, source, "sourceLocationId", conflicts, cancellationToken);
        }

        if (document.DestinationLocationId is { } destination && destination != movement.DestinationLocationId)
        {
            await CheckLocation(db, destination, "destinationLocationId", conflicts, cancellationToken);
        }

        // Corrections: a chosen or changed reason exists, is an Admin-created reason (not fixed) and is active.
        if (document.Type == MovementType.Correction && document.ReasonId is { } reasonId && reasonId != movement.ReasonId)
        {
            var reason = await db.MovementReasons.AsNoTracking().Where(r => r.Id == reasonId)
                .Select(r => new { r.IsActive, r.FixedKind }).FirstOrDefaultAsync(cancellationToken);
            if (reason is null)
            {
                conflicts["reasonId"] = ["notFound"];
            }
            else if (reason.FixedKind is not null)
            {
                conflicts["reasonId"] = ["notAllowed"];
            }
            else if (!reason.IsActive)
            {
                conflicts["reasonId"] = ["inactive"];
            }
        }

        // Corrections: a location that the movement does not use yet exists and is active (locked, so a deactivation waits for the save).
        var storedLineLocations = movement.Lines.Where(l => l.LocationId is not null).Select(l => l.LocationId!.Value).ToHashSet();
        var newLineLocations = document.Lines
            .Where(l => l.LocationId is { } location && !storedLineLocations.Contains(location))
            .Select(l => l.LocationId!.Value).Distinct().ToList();
        if (newLineLocations.Count > 0)
        {
            await db.LockIdsAsync<StockLocation>(newLineLocations, cancellationToken);
            var active = await db.StockLocations.AsNoTracking().Where(l => newLineLocations.Contains(l.Id))
                .Select(l => new { l.Id, l.IsActive }).ToDictionaryAsync(l => l.Id, l => l.IsActive, cancellationToken);
            for (var i = 0; i < document.Lines.Count; i++)
            {
                if (document.Lines[i].LocationId is not { } location || !newLineLocations.Contains(location))
                {
                    continue;
                }

                if (!active.TryGetValue(location, out var isActive))
                {
                    conflicts[$"lines[{i}].locationId"] = ["notFound"];
                }
                else if (!isActive)
                {
                    conflicts[$"lines[{i}].locationId"] = ["inactive"];
                }
            }
        }

        var articleIds = document.Lines.Select(l => l.ArticleId).Distinct().ToList();
        var articleNames = await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);
        for (var i = 0; i < document.Lines.Count; i++)
        {
            if (!articleNames.ContainsKey(document.Lines[i].ArticleId))
            {
                conflicts[$"lines[{i}].articleId"] = ["notFound"];
            }
        }

        var lineIds = document.Lines.Select(l => l.Id).ToList();
        var foreign = (await db.StockMovementLines.AsNoTracking()
            .Where(l => lineIds.Contains(l.Id) && l.MovementId != movement.Id)
            .Select(l => l.Id).ToListAsync(cancellationToken)).ToHashSet();
        for (var i = 0; i < document.Lines.Count; i++)
        {
            if (foreign.Contains(document.Lines[i].Id))
            {
                conflicts[$"lines[{i}].id"] = ["invalidLine"];
            }
        }

        var names = await LoadNames(
            db,
            [movement.VendorId, document.VendorId],
            MovementLocationIds(movement)
                .Concat(document.LocationIds.Select(l => (Guid?)l))
                .Concat(document.Lines.Select(l => l.LocationId))
                .Concat(document.Lines.SelectMany(l => l.Counts.Select(c => (Guid?)c.LocationId)))
                .Concat(new Guid?[] { document.SourceLocationId, document.DestinationLocationId }),
            [movement.ReasonId, document.ReasonId],
            cancellationToken);
        foreach (var (articleId, name) in articleNames)
        {
            names.Articles[articleId] = name;
        }

        return new References(conflicts, names, articleNames);
    }

    /// <summary>A transfer's source or destination that is chosen or changed: it exists (<c>notFound</c>) and is active (<c>inactive</c>).</summary>
    private static async Task CheckLocation(KilianDbContext db, Guid id, string field, Dictionary<string, string[]> conflicts, CancellationToken cancellationToken)
    {
        var location = await db.LockAsync<StockLocation>(id, cancellationToken);
        if (location is null)
        {
            conflicts[field] = ["notFound"];
        }
        else if (!location.IsActive)
        {
            conflicts[field] = ["inactive"];
        }
    }

    /// <summary>Every location a stored movement refers to: delivery locations, transfer source and destination, line locations.</summary>
    private static IEnumerable<Guid?> MovementLocationIds(StockMovement movement) =>
        movement.Locations.Select(l => (Guid?)l.LocationId)
            .Append(movement.SourceLocationId)
            .Append(movement.DestinationLocationId)
            .Concat(movement.Lines.Select(l => l.LocationId));

    /// <summary>The reason the server sets on a new movement; a correction's reason is chosen in the document.</summary>
    private static Guid? ServerReason(MovementType type) => type switch
    {
        MovementType.Delivery => MovementReason.PurchaseId,
        MovementType.Transfer => MovementReason.TransferId,
        _ => null,
    };

    private static async Task<MovementNames> LoadNames(
        KilianDbContext db,
        IEnumerable<Guid?> vendorIds,
        IEnumerable<Guid?> locationIds,
        IEnumerable<Guid?> reasonIds,
        CancellationToken cancellationToken)
    {
        var vendors = vendorIds.OfType<Guid>().Distinct().ToList();
        var locations = locationIds.OfType<Guid>().Distinct().ToList();
        var reasons = reasonIds.OfType<Guid>().Distinct().ToList();
        var names = new MovementNames();
        foreach (var vendor in await db.Vendors.AsNoTracking().Where(v => vendors.Contains(v.Id)).Select(v => new { v.Id, v.Name }).ToListAsync(cancellationToken))
        {
            names.Vendors[vendor.Id] = vendor.Name;
        }

        foreach (var location in await db.StockLocations.AsNoTracking().Where(l => locations.Contains(l.Id)).Select(l => new { l.Id, l.Name }).ToListAsync(cancellationToken))
        {
            names.Locations[location.Id] = location.Name;
        }

        foreach (var reason in await db.MovementReasons.AsNoTracking().Where(r => reasons.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
        {
            names.Reasons[reason.Id] = reason.Name;
        }

        return names;
    }

    /// <summary>
    /// Writes the diff to the tracked movement (whose lines, counts and locations are loaded; a new movement is empty). Removals are
    /// saved first, so a line that is removed and added again with another id never meets the unique index on article and location.
    /// The rest is saved by the caller together with the movement row and the history.
    /// </summary>
    private static async Task Apply(
        KilianDbContext db,
        StockMovement movement,
        MovementDocument document,
        MovementDiff diff,
        MovementNames names,
        CancellationToken cancellationToken)
    {
        // Phase 1: everything that frees a unique key.
        var removedAnything = false;
        foreach (var line in diff.Removed)
        {
            movement.Lines.Remove(line);
            db.StockMovementLines.Remove(line);
            removedAnything = true;
        }

        foreach (var change in diff.Changed)
        {
            var wanted = change.Updated.Counts.Select(c => c.LocationId).ToHashSet();
            foreach (var count in change.Stored.Counts.Where(c => !wanted.Contains(c.LocationId)).ToList())
            {
                change.Stored.Counts.Remove(count);
                db.StockMovementLineCounts.Remove(count);
                removedAnything = true;
            }
        }

        var wantedLocations = document.LocationIds.ToHashSet();
        foreach (var location in movement.Locations.Where(l => !wantedLocations.Contains(l.LocationId)).ToList())
        {
            movement.Locations.Remove(location);
            db.StockMovementLocations.Remove(location);
            removedAnything = true;
        }

        if (removedAnything && db.Entry(movement).State != EntityState.Added)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        // Phase 2: header, locations, then lines.
        if (diff.Header.Vendor)
        {
            movement.VendorId = document.VendorId;
        }

        if (diff.Header.Reason)
        {
            movement.ReasonId = document.ReasonId;
        }

        if (diff.Header.Source)
        {
            movement.SourceLocationId = document.SourceLocationId;
        }

        if (diff.Header.Destination)
        {
            movement.DestinationLocationId = document.DestinationLocationId;
        }

        for (var i = 0; i < document.LocationIds.Count; i++)
        {
            var locationId = document.LocationIds[i];
            if (movement.Locations.FirstOrDefault(l => l.LocationId == locationId) is { } existing)
            {
                existing.Position = (byte)i;
            }
            else
            {
                movement.Locations.Add(new StockMovementLocation { MovementId = movement.Id, LocationId = locationId, Position = (byte)i });
            }
        }

        foreach (var line in movement.Lines)
        {
            if (diff.Positions.TryGetValue(line.Id, out var position))
            {
                line.Position = position;
            }
        }

        foreach (var change in diff.Changed)
        {
            var stored = change.Stored;
            var updated = change.Updated;
            stored.ArticleName = names.Articles.GetValueOrDefault(updated.ArticleId, stored.ArticleName);
            stored.Quantity = updated.Quantity;
            stored.EnteredAs = updated.EnteredAs;
            stored.BaseStock = updated.BaseStock;
            foreach (var count in updated.Counts)
            {
                if (stored.Counts.FirstOrDefault(c => c.LocationId == count.LocationId) is { } existing)
                {
                    existing.Quantity = count.Quantity;
                }
                else
                {
                    stored.Counts.Add(new StockMovementLineCount { LineId = stored.Id, LocationId = count.LocationId, Quantity = count.Quantity });
                }
            }
        }

        foreach (var line in diff.Added)
        {
            movement.Lines.Add(new StockMovementLine
            {
                Id = line.Id,
                MovementId = movement.Id,
                Position = diff.Positions[line.Id],
                ArticleId = line.ArticleId,
                ArticleName = names.Articles.GetValueOrDefault(line.ArticleId, string.Empty),
                LocationId = line.LocationId,
                Quantity = line.Quantity,
                EnteredAs = line.EnteredAs,
                BaseStock = line.BaseStock,
                Counts = line.Counts.Select(c => new StockMovementLineCount { LineId = line.Id, LocationId = c.LocationId, Quantity = c.Quantity }).ToList(),
            });
        }
    }

    private static string DescribeConflicts(Dictionary<string, string[]> conflicts) =>
        string.Join(",", conflicts.Select(e => $"{e.Key}:{e.Value[0]}"));
}
