using System.Globalization;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Inventory;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Articles;

/// <summary>The <c>ArticleMovementRow</c> schema: the finalized movement that changed the stock of an article at one location.</summary>
public sealed record ArticleMovementRow(MovementRef Movement, DateTimeOffset FinalizedAt, ReasonRef Reason, LocationRef Location, decimal Change);

/// <summary>The <c>ArticleMovementPage</c> schema: one page of at most 50 rows (<see cref="PageCount"/> is at least 1).</summary>
public sealed record ArticleMovementPage(IReadOnlyList<ArticleMovementRow> Items, int Page, int PageSize, int PageCount, int MatchCount);

/// <summary>
/// <c>GET /api/articles/{id}/stock-movements</c> (change plan C8): the ledger rows of one article, one row per movement and location
/// with the summed change, newest effective time first (ties by movement, then by the newest ledger row). Drafts have no ledger rows.
/// </summary>
public static class ArticleMovements
{
    public static async Task<IResult> List(Guid id, HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var page = 1;
        if (context.Request.Query.TryGetValue("page", out var values) && values.FirstOrDefault()?.Trim() is { Length: > 0 } text)
        {
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out page))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["page"] = ["invalidNumber"] });
            }

            if (page < 1)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["page"] = ["outOfRange"] });
            }
        }

        if (!await db.Articles.AsNoTracking().AnyAsync(a => a.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        // IX_StockEntries_ArticleId_LocationId covers the article's rows (movement and delta included), so the only other reads are one
        // primary-key seek per movement for its status and effective time (Azure SQL Basic).
        var rows = db.StockEntries.AsNoTracking()
            .Where(e => e.ArticleId == id)
            .Join(
                db.StockMovements.Where(m => m.Status == MovementStatus.Finalized),
                e => e.MovementId,
                m => m.Id,
                (e, m) => new { e.Id, e.MovementId, e.LocationId, e.Delta, FinalizedAt = m.EffectiveAt!.Value })
            .GroupBy(x => new { x.MovementId, x.LocationId, x.FinalizedAt })
            .Select(g => new { g.Key.MovementId, g.Key.LocationId, g.Key.FinalizedAt, Change = g.Sum(x => x.Delta), LastEntryId = g.Max(x => x.Id) });

        var matchCount = await rows.CountAsync(cancellationToken);
        var pageRows = await rows
            .OrderByDescending(r => r.FinalizedAt).ThenByDescending(r => r.MovementId).ThenByDescending(r => r.LastEntryId)
            .Skip((page - 1) * FinalizedMovementPage.Size).Take(FinalizedMovementPage.Size)
            .ToListAsync(cancellationToken);

        var movementIds = pageRows.Select(r => r.MovementId).Distinct().ToList();
        var locationIds = pageRows.Select(r => r.LocationId).Distinct().ToList();
        var movements = await db.StockMovements.AsNoTracking().Where(m => movementIds.Contains(m.Id))
            .Select(m => new { m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt, m.InventoryRunId, m.ReasonId })
            .ToDictionaryAsync(m => m.Id, cancellationToken);
        var runs = await InventoryRunRef.LoadAsync(db, movements.Values.Select(m => m.InventoryRunId), cancellationToken);
        var reasonIds = movements.Values.Select(m => m.ReasonId).OfType<Guid>().Distinct().ToList();
        var reasons = await db.MovementReasons.AsNoTracking().Where(r => reasonIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => new ReasonRef(r.Id, r.Name, MovementReasonResponse.FixedKindName(r.FixedKind)), cancellationToken);
        var locations = await db.StockLocations.AsNoTracking().Where(l => locationIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => new LocationRef(l.Id, l.Name, l.IsActive), cancellationToken);

        var items = pageRows.Select(r =>
        {
            var movement = movements[r.MovementId];
            return new ArticleMovementRow(
                MovementRef.Of(movement.Id, movement.Type, movement.Status, movement.CreatedAt, movement.EffectiveAt, runs.GetValueOrDefault(movement.InventoryRunId ?? Guid.Empty)),
                r.FinalizedAt,
                reasons[movement.ReasonId!.Value],
                locations[r.LocationId],
                MovementResponse.Plain(r.Change));
        }).ToList();

        return Results.Ok(new ArticleMovementPage(items, page, FinalizedMovementPage.Size, FinalizedMovementPage.PageCountOf(matchCount), matchCount));
    }
}
