using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Inventory;
using Kilian.Api.Stock;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kilian.Api.Articles;

/// <summary>The helpers of <see cref="ArticleService"/>: the EAN and manufacturer-number checks, the refusals of a delete or a deactivation and the locked read of an article.</summary>
internal static partial class ArticleService
{
    private sealed record EanOwner(string Ean, Guid Id, string Name);

    private sealed record NumberOwner(Guid Id, string Name);

    /// <summary>
    /// The field errors of <paramref name="input"/> (400), or <c>null</c>. The price and "Bewertung" rules of the category are part of the
    /// answer when other fields are wrong too, so one response names every error; a request that is otherwise valid is checked again in the
    /// transaction, under the category lock. A missing or unknown category counts as normal goods.
    /// </summary>
    private static async Task<DomainRefusal?> ValidateAsync(KilianDbContext db, ArticleInput input, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(input.Validate());
        if (errors.Count == 0)
        {
            return null;
        }

        var commissionGoods = input.CategoryId is { } categoryId && await IsCommissionGoodsAsync(db, categoryId, cancellationToken);
        AddGoodsErrors(errors, input, commissionGoods);
        return DomainRefusal.Validation(errors);
    }

    /// <summary>Whether the category is "Kommissionsware" or one of its subcategories (feature 017). A category's parent never changes, so no lock is needed.</summary>
    private static async Task<bool> IsCommissionGoodsAsync(KilianDbContext db, Guid categoryId, CancellationToken cancellationToken) =>
        categoryId == Category.CommissionId
        || await db.Categories.AsNoTracking().Where(CommissionCategory.IsCommissionExpression).AnyAsync(c => c.Id == categoryId, cancellationToken);

    /// <summary>Normal goods need both prices (400 <c>required</c>); commission goods have no "Bewertung" (400 <c>notAllowed</c>).</summary>
    private static void AddGoodsErrors(Dictionary<string, string[]> errors, ArticleInput input, bool commissionGoods)
    {
        if (commissionGoods)
        {
            if (input.Valuation is not null)
            {
                errors.TryAdd("valuation", ["notAllowed"]);
            }

            return;
        }

        if (input.BuyingPrice is null)
        {
            errors.TryAdd("buyingPrice", ["required"]);
        }

        if (input.SellingPrice is null)
        {
            errors.TryAdd("sellingPrice", ["required"]);
        }
    }

    /// <summary>
    /// Makes the EANs of <paramref name="article"/> exactly <paramref name="eans"/> (in list order) plus, when asked, a new custom EAN: stored EANs
    /// that are not listed are removed, listed ones that are new are added. Returns the refusal (<c>eanAssigned</c>, <c>customRangeExhausted</c>), or
    /// <c>null</c>. The EAN of another article is refused before anything is written; a concurrent write that wins the race is caught at the save.
    /// </summary>
    private static async Task<DomainRefusal?> ReplaceEansAsync(
        IDbContextTransaction transaction,
        KilianDbContext db,
        Article article,
        IReadOnlyList<string> eans,
        bool generateCustomEan,
        string? mainEan,
        ILogger logger,
        HistoryEvent historyEvent,
        CancellationToken cancellationToken)
    {
        if (await FindOwnerAsync(db, eans, article.Id, cancellationToken) is { } owner)
        {
            return EanAssigned(logger, historyEvent, owner);
        }

        string? custom = null;
        if (generateCustomEan)
        {
            if (await CustomEans.NextAsync(db, cancellationToken) is not { } next)
            {
                logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "customRangeExhausted");
                await transaction.RollbackAsync(cancellationToken);
                return DomainRefusal.Conflict("customRangeExhausted");
            }

            custom = next;
        }

        var wanted = eans.ToHashSet(StringComparer.Ordinal);
        var kept = article.Eans.Where(e => wanted.Contains(e.Ean)).ToList();
        var keptSet = kept.Select(e => e.Ean).ToHashSet(StringComparer.Ordinal);
        var added = eans.Where(e => !keptSet.Contains(e)).ToList();
        if (custom is not null)
        {
            added.Add(custom);
        }

        var currentMain = article.Eans.FirstOrDefault(e => e.IsMain);
        var main = MainEan.Resolve(currentMain?.Ean, kept.Select(e => new StoredEan(e.Ean, e.AddedOrder)).ToList(), added, mainEan);
        if (main.Error is { } mainError)
        {
            logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "mainEan:" + mainError);
            await transaction.RollbackAsync(cancellationToken);
            return DomainRefusal.Validation(new Dictionary<string, string[]> { ["mainEan"] = [mainError] });
        }

        foreach (var removed in article.Eans.Where(e => !wanted.Contains(e.Ean)).ToList())
        {
            article.Eans.Remove(removed);
            db.ArticleEans.Remove(removed);
        }

        if (currentMain is not null && currentMain.Ean != main.MainEan)
        {
            // Clear the old flag in the database first, so the filtered unique index never sees two main EANs whatever order EF writes the rows in.
            await db.ArticleEans.Where(e => e.ArticleId == article.Id && e.IsMain).ExecuteUpdateAsync(s => s.SetProperty(e => e.IsMain, false), cancellationToken);
            if (db.Entry(currentMain).State != EntityState.Deleted)
            {
                currentMain.IsMain = false;
                db.Entry(currentMain).Property(e => e.IsMain).OriginalValue = false;
            }
        }

        foreach (var ean in added)
        {
            // EF inserts new rows sorted by key, not in list order; the order values are taken from the sequence here, in list order.
            var order = await NextAddedOrderAsync(db, cancellationToken);
            article.Eans.Add(new ArticleEan { Ean = ean, IsMain = ean == main.MainEan, AddedOrder = order });
        }

        foreach (var existing in kept.Where(e => e.Ean == main.MainEan && !e.IsMain))
        {
            existing.IsMain = true;
        }

        return null;
    }

    /// <summary>The next value of the sequence <c>ArticleEanOrder</c>, read on the context's connection and transaction (a sequence call cannot be composed into an EF query).</summary>
    private static async Task<long> NextAddedOrderAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT NEXT VALUE FOR ArticleEanOrder";
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }

    /// <summary>The first of <paramref name="eans"/> (in list order) that an article other than <paramref name="ownId"/> already carries, with that article.</summary>
    private static async Task<EanOwner?> FindOwnerAsync(KilianDbContext db, IReadOnlyList<string> eans, Guid ownId, CancellationToken cancellationToken)
    {
        if (eans.Count == 0)
        {
            return null;
        }

        var owners = await db.ArticleEans.AsNoTracking()
            .Where(e => eans.Contains(e.Ean) && e.ArticleId != ownId)
            .Select(e => new EanOwner(e.Ean, e.Article!.Id, e.Article.Name))
            .ToListAsync(cancellationToken);
        return eans.Select(ean => owners.FirstOrDefault(o => o.Ean == ean)).FirstOrDefault(o => o is not null);
    }

    /// <summary>
    /// The refusal of a delete while the article is referred to: finalized movements (<c>hasStockMovements</c>) first, then count entries
    /// of inventory runs (<c>hasInventoryEntries</c>). <c>null</c> when nothing refers to it.
    /// </summary>
    private static async Task<DomainRefusal?> ReferenceRefusal(KilianDbContext db, ILogger logger, Guid id, CancellationToken cancellationToken)
    {
        var movements = await MovementReferences.CountForArticle(db, id, cancellationToken);
        if (movements > 0)
        {
            return HasStockMovements(logger, id, movements);
        }

        var entries = await db.InventoryEntries.AsNoTracking().CountAsync(e => e.ArticleId == id, cancellationToken);
        return entries > 0 ? HasInventoryEntries(logger, id, entries) : null;
    }

    /// <summary>409 <c>hasStockMovements</c> with the number of finalized movements that refer to the article (contract <c>ArticleRefusal</c>).</summary>
    private static DomainRefusal HasStockMovements(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Article {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasStockMovements");
        return DomainRefusal.Conflict("hasStockMovements", new Dictionary<string, object?> { ["count"] = count });
    }

    /// <summary>409 <c>hasInventoryEntries</c> with the number of count entries of inventory runs that refer to the article (contract <c>ArticleRefusal</c>).</summary>
    private static DomainRefusal HasInventoryEntries(ILogger logger, Guid id, int count)
    {
        logger.LogInformation("Article {Id} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasInventoryEntries");
        return DomainRefusal.Conflict("hasInventoryEntries", new Dictionary<string, object?> { ["count"] = count });
    }

    /// <summary>409 <c>hasStock</c> with the article's total stock (contract <c>ArticleRefusal</c>): deactivation refused.</summary>
    private static DomainRefusal HasStock(ILogger logger, Guid id, decimal stockTotal)
    {
        logger.LogInformation("Article {Id} {Event} refused, {Code}", id, HistoryEvent.Deactivated, "hasStock");
        return DomainRefusal.Conflict("hasStock", new Dictionary<string, object?> { ["stockTotal"] = stockTotal });
    }

    private static DomainRefusal EanAssigned(ILogger logger, HistoryEvent historyEvent, EanOwner owner)
    {
        logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "eanAssigned");
        return DomainRefusal.Conflict(
            "eanAssigned",
            new Dictionary<string, object?>
            {
                ["ean"] = owner.Ean,
                ["article"] = new Dictionary<string, object?> { ["id"] = owner.Id, ["name"] = owner.Name },
            });
    }

    /// <summary>The article of <paramref name="vendorId"/> other than <paramref name="ownId"/> that holds <paramref name="number"/> (the database collation ignores capitalisation).</summary>
    private static async Task<NumberOwner?> FindNumberOwnerAsync(KilianDbContext db, Guid vendorId, string? number, Guid ownId, CancellationToken cancellationToken)
    {
        if (number is null)
        {
            return null;
        }

        return await db.Articles.AsNoTracking()
            .Where(a => a.VendorId == vendorId && a.ManufacturerNumber == number && a.Id != ownId)
            .Select(a => new NumberOwner(a.Id, a.Name))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static DomainRefusal ManufacturerNumberAssigned(ILogger logger, HistoryEvent historyEvent, string number, NumberOwner owner)
    {
        logger.LogInformation("Article {Event} refused, {Code}", historyEvent, "manufacturerNumberAssigned");
        return DomainRefusal.Conflict(
            "manufacturerNumberAssigned",
            new Dictionary<string, object?>
            {
                ["manufacturerNumber"] = number,
                ["article"] = new Dictionary<string, object?> { ["id"] = owner.Id, ["name"] = owner.Name },
            });
    }

    private static async Task<DomainRefusal> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Articles.AsNoTracking().AnyAsync(a => a.Id == id, cancellationToken) ? DomainRefusal.PreconditionFailed() : DomainRefusal.NotFound();

    /// <summary>A detached copy for the history diff; the tracked entity is changed afterwards. Vendor, category (with parent) and EANs must be loaded.</summary>
    internal static Article Copy(Article article) => new()
    {
        Id = article.Id,
        Name = article.Name,
        ManufacturerNumber = article.ManufacturerNumber,
        VendorId = article.VendorId,
        Vendor = article.Vendor,
        CategoryId = article.CategoryId,
        Category = article.Category,
        BuyingPrice = article.BuyingPrice,
        SellingPrice = article.SellingPrice,
        Valuation = article.Valuation,
        IsActive = article.IsActive,
        RowVersion = article.RowVersion,
        Eans = article.Eans.Select(e => new ArticleEan { Ean = e.Ean, ArticleId = e.ArticleId, IsMain = e.IsMain, AddedOrder = e.AddedOrder }).ToList(),
    };

    /// <summary>Locks the article, rechecks the precondition against the locked row and loads vendor, category (with parent) and EANs; <c>null</c> article with a refusal otherwise.</summary>
    private static async Task<(Article? Article, DomainRefusal? Refusal)> LockArticleAsync(
        KilianDbContext db,
        string? ifMatch,
        Guid id,
        bool loadVendor,
        bool loadCategory,
        CancellationToken cancellationToken)
    {
        var article = await db.LockAsync<Article>(id, cancellationToken);
        if (article is null)
        {
            return (null, DomainRefusal.NotFound());
        }

        if (CheckPreconditions(ifMatch, article.RowVersion) is { } stale)
        {
            return (null, stale);
        }

        if (loadVendor)
        {
            await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
        }

        if (loadCategory)
        {
            await db.Entry(article).Reference(a => a.Category).LoadAsync(cancellationToken);
            await db.Entry(article.Category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
        }

        await db.Entry(article).Collection(a => a.Eans).LoadAsync(cancellationToken);
        return (article, null);
    }

    /// <summary>
    /// The checks of <see cref="Preconditions.Check"/> on the values of the request: the article exists (404), <c>If-Match</c> is present and not
    /// <c>*</c> (428), it is one well-formed ETag that matches the current <c>rowversion</c> (412).
    /// </summary>
    private static DomainRefusal? CheckPreconditions(string? ifMatch, byte[]? currentRowVersion)
    {
        if (currentRowVersion is null)
        {
            return DomainRefusal.NotFound();
        }

        switch (ETags.ParseIfMatch(ifMatch, out var expected))
        {
            case IfMatchResult.Missing:
                return DomainRefusal.PreconditionRequired();
            case IfMatchResult.Malformed:
                return DomainRefusal.PreconditionFailed();
        }

        return currentRowVersion.AsSpan().SequenceEqual(expected) ? null : DomainRefusal.PreconditionFailed();
    }

    /// <summary>The 404, 428 and 412 refusals, in this order (research R7), from a fresh read of the article; <c>null</c> when the request may go on.</summary>
    private static async Task<DomainRefusal?> CheckPreconditionsAsync(KilianDbContext db, Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var rowVersion = await db.Articles.AsNoTracking().Where(a => a.Id == id).Select(a => a.RowVersion).FirstOrDefaultAsync(cancellationToken);
        return CheckPreconditions(ifMatch, rowVersion);
    }
}
