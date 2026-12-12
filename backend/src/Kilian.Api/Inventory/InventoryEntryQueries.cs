using Kilian.Api.Articles;
using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>The read models of the inventory entries: the visible run status, one entry and the articles of entries.</summary>
internal static class InventoryEntryQueries
{
    /// <summary>The status of a run the caller may see: <c>null</c> when the run is missing, or closed or booked for a caller without <c>inventory.manage</c>.</summary>
    internal static async Task<InventoryStatus?> VisibleRunStatus(KilianDbContext db, Guid id, bool manage, CancellationToken cancellationToken)
    {
        var status = await db.InventoryRuns.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => (InventoryStatus?)r.Status)
            .FirstOrDefaultAsync(cancellationToken);
        return status is null || (!manage && status != InventoryStatus.Open) ? null : status;
    }

    /// <summary>One entry with its article and vendor, as stored now.</summary>
    internal static async Task<InventoryEntryResponse> ReadEntryAsync(KilianDbContext db, Guid entryId, bool showActor, CancellationToken cancellationToken)
    {
        var entry = await db.InventoryEntries.AsNoTracking().FirstAsync(e => e.Id == entryId, cancellationToken);
        var articles = await ArticlesOf(db, [entry.ArticleId], cancellationToken);
        return InventoryEntryResponse.From(entry, articles[entry.ArticleId], showActor);
    }

    /// <summary>The articles with their vendors by id, in one query.</summary>
    internal static async Task<Dictionary<Guid, Article>> ArticlesOf(KilianDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Articles.AsNoTracking()
            .Include(a => a.Vendor)
            .Include(a => a.Eans)
            .Where(a => ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
}
