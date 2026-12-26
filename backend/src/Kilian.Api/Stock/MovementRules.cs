using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.StockLocations;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// The rules a saved draft document must meet against the stored state: references (409 field errors), <c>headerLocked</c>,
/// <c>vendorMismatch</c> and <c>articleInactive</c>. Refusals are data (<see cref="DomainRefusal"/>), the endpoint answers them.
/// </summary>
internal static class MovementRules
{
    internal sealed record References(Dictionary<string, string[]> Conflicts, MovementNames Names, Dictionary<Guid, string> ArticleNames);

    /// <summary>
    /// Checks the document against stored state inside the transaction (data-model "Validation codes", 409 field errors): a vendor or
    /// location that is chosen or changed exists and is active (read with an update lock, so a concurrent deactivation waits), the
    /// articles exist, and no line id belongs to another movement. A vendor or location that stays as it is may be inactive by now.
    /// Also loads the names the history needs.
    /// </summary>
    internal static async Task<References> CheckReferences(KilianDbContext db, StockMovement movement, MovementDocument document, CancellationToken cancellationToken)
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
        if (document.Type == MovementType.Correction && movement.RevertsMovementId is null && document.ReasonId is { } reasonId && reasonId != movement.ReasonId)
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

        var names = await StockMovementQueries.LoadNames(
            db,
            [movement.VendorId, document.VendorId],
            StockMovementQueries.MovementLocationIds(movement)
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

    /// <summary>
    /// 409 <c>headerLocked</c> (change plan C12): while the stored draft has lines and the saved document still has lines, the fields the
    /// lines depend on cannot change: a transfer's source and destination, a correction's reason and location (the location is on its
    /// lines, so a line at a location the draft did not use is a changed location). A revert draft's reason is fixed anyway. Names as
    /// the document uses them; <c>null</c> when nothing is locked.
    /// </summary>
    internal static DomainRefusal? HeaderLocked(StockMovement movement, MovementDocument document)
    {
        if (movement.Lines.Count == 0 || document.Lines.Count == 0)
        {
            return null;
        }

        var fields = new List<string>();
        switch (document.Type)
        {
            case MovementType.Transfer:
                if (movement.SourceLocationId != document.SourceLocationId)
                {
                    fields.Add("sourceLocationId");
                }

                if (movement.DestinationLocationId != document.DestinationLocationId)
                {
                    fields.Add("destinationLocationId");
                }

                break;
            case MovementType.Correction:
                if (movement.RevertsMovementId is null && movement.ReasonId != document.ReasonId)
                {
                    fields.Add("reasonId");
                }

                var storedLocations = movement.Lines.Select(l => l.LocationId).ToHashSet();
                if (document.Lines.Any(l => !storedLocations.Contains(l.LocationId)))
                {
                    fields.Add("locationId");
                }

                break;
        }

        return fields.Count == 0 ? null : DomainRefusal.Conflict("headerLocked", new Dictionary<string, object?> { ["fields"] = fields });
    }

    /// <summary>
    /// 409 <c>vendorMismatch</c> (change plan C11): the ids of the delivery lines (in document order) whose article belongs to another
    /// vendor than the delivery's. Without a vendor nothing can mismatch; a deleted article is <c>notFound</c> elsewhere.
    /// </summary>
    internal static async Task<DomainRefusal?> VendorMismatch(KilianDbContext db, MovementDocument document, CancellationToken cancellationToken)
    {
        if (document.Type != MovementType.Delivery || document.VendorId is not { } vendorId)
        {
            return null;
        }

        var articleIds = document.Lines.Select(l => l.ArticleId).Distinct().ToList();
        var foreign = (await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id) && a.VendorId != vendorId)
            .Select(a => a.Id).ToListAsync(cancellationToken)).ToHashSet();
        var lineIds = document.Lines.Where(l => foreign.Contains(l.ArticleId)).Select(l => l.Id).ToList();
        return lineIds.Count == 0 ? null : DomainRefusal.Conflict("vendorMismatch", new Dictionary<string, object?> { ["lineIds"] = lineIds });
    }

    /// <summary>
    /// 409 <c>articleInactive</c> (change plan C13): the ids of the lines that are new in this save (not in the stored draft) whose
    /// article is deactivated. Lines already in the draft still save, so the user can edit or remove them; finalize refuses them.
    /// </summary>
    internal static async Task<DomainRefusal?> ArticleInactive(KilianDbContext db, StockMovement movement, MovementDocument document, CancellationToken cancellationToken)
    {
        var stored = movement.Lines.Select(l => l.Id).ToHashSet();
        var added = document.Lines.Where(l => !stored.Contains(l.Id)).ToList();
        if (added.Count == 0)
        {
            return null;
        }

        var articleIds = added.Select(l => l.ArticleId).Distinct().ToList();
        var inactive = (await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id) && !a.IsActive)
            .Select(a => a.Id).ToListAsync(cancellationToken)).ToHashSet();
        var lineIds = added.Where(l => inactive.Contains(l.ArticleId)).Select(l => l.Id).ToList();
        return lineIds.Count == 0 ? null : DomainRefusal.Conflict("articleInactive", new Dictionary<string, object?> { ["lineIds"] = lineIds });
    }

    /// <summary>
    /// 409 <c>commissionArticle</c> (feature 017, FR-016, research R7): the ids of the lines of the document (in document order) whose article is
    /// commission goods. Those have no stock and take no delivery, transfer or correction, neither when saved nor when finalized.
    /// </summary>
    internal static async Task<DomainRefusal?> CommissionArticle(KilianDbContext db, MovementDocument document, CancellationToken cancellationToken)
    {
        var commission = await CommissionCategory.ArticleIdsAsync(db, document.Lines.Select(l => l.ArticleId), cancellationToken);
        var lineIds = document.Lines.Where(l => commission.Contains(l.ArticleId)).Select(l => l.Id).ToList();
        return lineIds.Count == 0 ? null : DomainRefusal.Conflict("commissionArticle", new Dictionary<string, object?> { ["lineIds"] = lineIds });
    }

    /// <summary>A transfer's source or destination that is chosen or changed: it exists (<c>notFound</c>) and is active (<c>inactive</c>).</summary>
    internal static async Task CheckLocation(KilianDbContext db, Guid id, string field, Dictionary<string, string[]> conflicts, CancellationToken cancellationToken)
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

    /// <summary>The reason the server sets on a new movement; a correction's reason is chosen in the document.</summary>
    internal static Guid? ServerReason(MovementType type) => type switch
    {
        MovementType.Delivery => MovementReason.PurchaseId,
        MovementType.Transfer => MovementReason.TransferId,
        _ => null,
    };

    internal static string DescribeConflicts(Dictionary<string, string[]> conflicts) =>
        string.Join(",", conflicts.Select(e => $"{e.Key}:{e.Value[0]}"));
}
