using System.Security.Claims;
using Kilian.Api.Auth;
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

/// <summary>
/// The rules and transactions of article master data (data-model.md, research R3 and R8). A write reads the vendor and the category it
/// references with update locks (see <see cref="RowLocks"/>) in the same transaction as the article, so a concurrent deactivation,
/// deletion or new subcategory is serialised with it. Lock order: vendor, then category. Whether the prices are required (normal goods) or
/// the "Bewertung" is refused (commission goods, feature 017) follows from the category and is decided in that transaction. Returns data and refusals;
/// <see cref="ArticleEndpoints"/> builds the HTTP answers.
/// </summary>
internal static partial class ArticleService
{
    private const string LogCategory = "Kilian.Api.Articles";

    public static async Task<ArticleOutcome> CreateAsync(
        ArticleRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!request.JsonContentType)
        {
            return new ArticleOutcome(null, null, DomainRefusal.UnsupportedMediaType());
        }

        if (await request.ReadObject(cancellationToken) is not { } root)
        {
            return new ArticleOutcome(null, null, DomainRefusal.InvalidBody());
        }

        var input = ArticleInput.From(root);
        if (await ValidateAsync(db, input, cancellationToken) is { } invalid)
        {
            return new ArticleOutcome(null, null, invalid);
        }

        var vendorId = input.VendorId!.Value;
        var categoryId = input.CategoryId!.Value;
        var eans = input.NormalisedEans();
        var mainEan = input.NormalisedMainEan();
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.InTransactionAsync<ArticleOutcome>(async transaction =>
        {

            // Lock order: vendor, then category. Neither can be deleted, deactivated or given subcategories before this transaction ends.
            var vendor = await db.LockAsync<Vendor>(vendorId, cancellationToken);
            var category = await db.LockAsync<Category>(categoryId, cancellationToken);

            var goodsErrors = new Dictionary<string, string[]>();
            AddGoodsErrors(goodsErrors, input, commissionGoods: category is not null && CommissionCategory.IsBuiltInOrCommission(category));
            if (goodsErrors.Count > 0)
            {
                return new ArticleOutcome(null, null, DomainRefusal.Validation(goodsErrors));
            }

            var conflicts = new Dictionary<string, string[]>();
            if (vendor is null)
            {
                conflicts["vendorId"] = ["notFound"];
            }
            else if (!vendor.IsActive)
            {
                conflicts["vendorId"] = ["inactive"];
            }

            if (category is null)
            {
                conflicts["categoryId"] = ["notFound"];
            }
            else if (category.Id == Category.CommissionId)
            {
                conflicts["categoryId"] = ["builtInCategory"];
            }
            else if (!category.IsActive)
            {
                conflicts["categoryId"] = ["inactive"];
            }
            else if (await db.Categories.AsNoTracking().AnyAsync(c => c.ParentId == categoryId, cancellationToken))
            {
                conflicts["categoryId"] = ["notLeaf"];
            }

            if (conflicts.Count > 0)
            {
                return new ArticleOutcome(null, conflicts);
            }

            await db.Entry(category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
            if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, Guid.Empty, cancellationToken) is { } numberOwner)
            {
                return new ArticleOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Created, input.TrimmedManufacturerNumber!, numberOwner));
            }

            var article = new Article
            {
                Name = input.TrimmedName!,
                ManufacturerNumber = input.TrimmedManufacturerNumber,
                VendorId = vendorId,
                Vendor = vendor,
                CategoryId = categoryId,
                Category = category,
                BuyingPrice = input.BuyingPrice,
                SellingPrice = input.SellingPrice,
                Valuation = input.Valuation,
            };

            if (await ReplaceEansAsync(transaction, db, article, eans, input.GenerateCustomEan, mainEan, logger, HistoryEvent.Created, cancellationToken) is { } eanRefusal)
            {
                return new ArticleOutcome(null, null, eanRefusal);
            }

            db.Articles.Add(article);
            var actor = CurrentUser.From(user, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, article.Id, HistoryEvent.Created, actor, time.GetUtcNow(), ArticleHistory.Created(article));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another request committed one of the EANs or the manufacturer number between the check and the insert.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                if (await FindOwnerAsync(db, eans, article.Id, cancellationToken) is { } winner)
                {
                    return new ArticleOutcome(null, null, EanAssigned(logger, HistoryEvent.Created, winner));
                }

                if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, article.Id, cancellationToken) is { } numberWinner)
                {
                    return new ArticleOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Created, input.TrimmedManufacturerNumber!, numberWinner));
                }

                throw;
            }

            return new ArticleOutcome(article, null);
        }, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome;
        }

        if (outcome.Article is not { } created)
        {
            var conflicts = outcome.Conflicts!;
            logger.LogInformation("Article {Event} refused, {Code}", HistoryEvent.Created, string.Join(",", conflicts.Select(e => $"{e.Key}:{e.Value[0]}")));
            return outcome;
        }

        logger.LogInformation("Article {Id} {Event}, {EanCount} EANs", created.Id, HistoryEvent.Created, created.Eans.Count);
        return outcome;
    }

    public static async Task<ArticleOutcome> UpdateAsync(
        Guid id,
        ArticleRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Order (research R7): existence, If-Match presence, If-Match value, then the body.
        if (await CheckPreconditionsAsync(db, id, request.IfMatch, cancellationToken) is { } refusal)
        {
            return new ArticleOutcome(null, null, refusal);
        }

        if (!request.JsonContentType)
        {
            return new ArticleOutcome(null, null, DomainRefusal.UnsupportedMediaType());
        }

        if (await request.ReadObject(cancellationToken) is not { } root)
        {
            return new ArticleOutcome(null, null, DomainRefusal.InvalidBody());
        }

        var input = ArticleInput.From(root);
        if (await ValidateAsync(db, input, cancellationToken) is { } invalid)
        {
            return new ArticleOutcome(null, null, invalid);
        }

        var vendorId = input.VendorId!.Value;
        var categoryId = input.CategoryId!.Value;
        var eans = input.NormalisedEans();
        var mainEan = input.NormalisedMainEan();
        var logger = loggers.CreateLogger(LogCategory);

        var outcome = await db.InTransactionAsync<ArticleOutcome>(async transaction =>
        {

            // Only a vendor or category that changes is checked and locked (FR-006); lock order: vendor, category, then the article.
            var current = await db.Articles.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.VendorId, a.CategoryId }).FirstOrDefaultAsync(cancellationToken);
            if (current is null)
            {
                return new ArticleOutcome(null, null, DomainRefusal.NotFound(), false);
            }

            var vendorChanges = vendorId != current.VendorId;
            var categoryChanges = categoryId != current.CategoryId;
            var newVendor = vendorChanges ? await db.LockAsync<Vendor>(vendorId, cancellationToken) : null;
            var newCategory = categoryChanges ? await db.LockAsync<Category>(categoryId, cancellationToken) : null;

            var (article, stale) = await LockArticleAsync(db, request.IfMatch, id, loadVendor: !vendorChanges, loadCategory: !categoryChanges, cancellationToken);
            if (article is null)
            {
                return new ArticleOutcome(null, null, stale, false);
            }

            // Normal and commission goods never change sides (FR-008), so the article's side decides what its prices and "Bewertung"
            // may be. A request that tries to cross is refused below instead. The locked article keeps its category, and a category
            // keeps its parent, so no lock on the old category is needed.
            var wasCommission = categoryChanges
                ? await IsCommissionGoodsAsync(db, article.CategoryId, cancellationToken)
                : CommissionCategory.IsBuiltInOrCommission(article.Category!);
            var crosses = newCategory is not null && newCategory.Id != Category.CommissionId && CommissionCategory.IsCommission(newCategory) != wasCommission;
            if (!crosses)
            {
                var goodsErrors = new Dictionary<string, string[]>();
                AddGoodsErrors(goodsErrors, input, newCategory is null ? wasCommission : CommissionCategory.IsBuiltInOrCommission(newCategory));
                if (goodsErrors.Count > 0)
                {
                    return new ArticleOutcome(null, null, DomainRefusal.Validation(goodsErrors), false);
                }
            }

            var conflicts = new Dictionary<string, string[]>();
            if (vendorChanges)
            {
                if (newVendor is null)
                {
                    conflicts["vendorId"] = ["notFound"];
                }
                else if (!newVendor.IsActive)
                {
                    conflicts["vendorId"] = ["inactive"];
                }
            }

            if (categoryChanges)
            {
                if (newCategory is null)
                {
                    conflicts["categoryId"] = ["notFound"];
                }
                else if (newCategory.Id == Category.CommissionId)
                {
                    conflicts["categoryId"] = ["builtInCategory"];
                }
                else if (crosses)
                {
                    conflicts["categoryId"] = ["commissionBoundary"];
                }
                else if (!newCategory.IsActive)
                {
                    conflicts["categoryId"] = ["inactive"];
                }
                else if (await db.Categories.AsNoTracking().AnyAsync(c => c.ParentId == categoryId, cancellationToken))
                {
                    conflicts["categoryId"] = ["notLeaf"];
                }
            }

            if (conflicts.Count > 0)
            {
                return new ArticleOutcome(null, conflicts, null, false);
            }

            if (vendorChanges)
            {
                await db.Entry(article).Reference(a => a.Vendor).LoadAsync(cancellationToken);
            }

            if (categoryChanges)
            {
                await db.Entry(article).Reference(a => a.Category).LoadAsync(cancellationToken);
                await db.Entry(article.Category!).Reference(c => c.Parent).LoadAsync(cancellationToken);
            }

            var before = Copy(article);
            if (vendorChanges)
            {
                article.VendorId = vendorId;
                article.Vendor = newVendor;
            }

            if (categoryChanges)
            {
                await db.Entry(newCategory!).Reference(c => c.Parent).LoadAsync(cancellationToken);
                article.CategoryId = categoryId;
                article.Category = newCategory;
            }

            if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, id, cancellationToken) is { } numberOwner)
            {
                return new ArticleOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Changed, input.TrimmedManufacturerNumber!, numberOwner), false);
            }

            article.Name = input.TrimmedName!;
            article.ManufacturerNumber = input.TrimmedManufacturerNumber;
            article.BuyingPrice = input.BuyingPrice;
            article.SellingPrice = input.SellingPrice;
            article.Valuation = input.Valuation;
            if (await ReplaceEansAsync(transaction, db, article, eans, input.GenerateCustomEan, mainEan, logger, HistoryEvent.Changed, cancellationToken) is { } eanRefusal)
            {
                return new ArticleOutcome(null, null, eanRefusal, false);
            }

            var changes = ArticleHistory.Changed(before, article);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag. Discard the tracked edits (a skipped custom number stays skipped).
                return new ArticleOutcome(null, null, null, false);
            }

            // The entity is written even when only the EANs changed, so the rowversion (and with it the ETag) covers them.
            db.Entry(article).Property(a => a.Name).IsModified = true;
            var actor = CurrentUser.From(user, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, id, HistoryEvent.Changed, actor, time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);

                // A changed default valuation reaches the open inventory runs in the same transaction (inventory research R6).
                // Without a "Bewertung" and a buying price (commission article, feature 017) there is no default and nothing counted.
                if (Valuation.DefaultChanged(before, article) && (article.Valuation ?? article.BuyingPrice) is not null)
                {
                    await Valuation.RevalueOpenRunsAsync(db, id, Valuation.DefaultFor(article).Value, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new ArticleOutcome(null, null, gone, false);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // Another request committed one of the EANs or the manufacturer number between the check and the write.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                if (await FindOwnerAsync(db, eans, id, cancellationToken) is { } winner)
                {
                    return new ArticleOutcome(null, null, EanAssigned(logger, HistoryEvent.Changed, winner), false);
                }

                if (await FindNumberOwnerAsync(db, vendorId, input.TrimmedManufacturerNumber, id, cancellationToken) is { } numberWinner)
                {
                    return new ArticleOutcome(null, null, ManufacturerNumberAssigned(logger, HistoryEvent.Changed, input.TrimmedManufacturerNumber!, numberWinner), false);
                }

                throw;
            }

            return new ArticleOutcome(article, null, null, true);
        }, cancellationToken);

        if (outcome.Refusal is not null)
        {
            return outcome;
        }

        if (outcome.Conflicts is { } refused)
        {
            logger.LogInformation("Article {Event} refused, {Code}", HistoryEvent.Changed, string.Join(",", refused.Select(e => $"{e.Key}:{e.Value[0]}")));
            return outcome;
        }

        db.ChangeTracker.Clear();
        if (outcome.Changed)
        {
            logger.LogInformation("Article {Id} {Event}, {EanCount} EANs", id, HistoryEvent.Changed, outcome.Article!.Eans.Count);
        }

        return outcome;
    }

    public static async Task<ArticleOutcome> SetActiveAsync(
        Guid id,
        ArticleRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await CheckPreconditionsAsync(db, id, request.IfMatch, cancellationToken) is { } refusal)
        {
            return new ArticleOutcome(null, null, refusal);
        }

        if (!request.JsonContentType)
        {
            return new ArticleOutcome(null, null, DomainRefusal.UnsupportedMediaType());
        }

        if (await request.ReadObject(cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
        {
            return new ArticleOutcome(null, null, DomainRefusal.Validation(new Dictionary<string, string[]> { ["isActive"] = ["required"] }));
        }

        var logger = loggers.CreateLogger(LogCategory);
        var outcome = await db.InTransactionAsync<ArticleOutcome>(async transaction =>
        {

            var (article, stale) = await LockArticleAsync(db, request.IfMatch, id, loadVendor: true, loadCategory: true, cancellationToken);
            if (article is null)
            {
                return new ArticleOutcome(null, null, stale, false);
            }

            if (article.IsActive == isActive)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new ArticleOutcome(article, null, null, false);
            }

            if (!isActive)
            {
                // The article row is locked, so a delivery finalize that touches the article waits for this transaction (or finished before it).
                var totals = await ArticleStock.TotalsAsync(db, [id], cancellationToken);
                if (totals.GetValueOrDefault(id) is var total && total != 0)
                {
                    return new ArticleOutcome(null, null, HasStock(loggers.CreateLogger(LogCategory), id, MovementResponse.Plain(total)), false);
                }
            }

            var before = Copy(article);
            article.IsActive = isActive;
            var changes = isActive ? ArticleHistory.Reactivated(before, article) : ArticleHistory.Deactivated(before, article);
            var actor = CurrentUser.From(user, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, id, isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated, actor, time.GetUtcNow(), changes);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new ArticleOutcome(null, null, gone, false);
            }

            return new ArticleOutcome(article, null, null, true);
        }, cancellationToken);

        if (outcome.Changed)
        {
            logger.LogInformation("Article {Id} {Event}", id, isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated);
        }

        return outcome;
    }

    public static async Task<ArticleOutcome> DeleteAsync(
        Guid id,
        ArticleRequest request,
        ClaimsPrincipal user,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (await CheckPreconditionsAsync(db, id, request.IfMatch, cancellationToken) is { } refusal)
        {
            return new ArticleOutcome(null, null, refusal);
        }

        var logger = loggers.CreateLogger(LogCategory);
        var result = await db.InTransactionAsync<ArticleOutcome>(async transaction =>
        {

            var (article, stale) = await LockArticleAsync(db, request.IfMatch, id, loadVendor: true, loadCategory: true, cancellationToken);
            if (article is null)
            {
                return new ArticleOutcome(null, null, stale!);
            }

            // Research R9: a ledger row of the article (any finalized movement) refuses the delete, and so does a count entry of an inventory
            // run (007, spec edge case). The foreign keys are the backstop (see the catch below); the article lock above keeps a finalization
            // or a new entry of the article out until this ends.
            if (await ReferenceRefusal(db, logger, id, cancellationToken) is { } referenced)
            {
                return new ArticleOutcome(null, null, referenced);
            }

            var actor = CurrentUser.From(user, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Article, id, HistoryEvent.Deleted, actor, time.GetUtcNow(), ArticleHistory.Deleted(article));
            db.Articles.Remove(article);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                var gone = await Gone(db, id, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new ArticleOutcome(null, null, gone);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsForeignKeyViolation(exception))
            {
                // A movement was finalized or an entry counted between the check and the delete: the foreign key refuses it and nothing is written.
                db.ChangeTracker.Clear();
                if (await ReferenceRefusal(db, logger, id, cancellationToken) is { } raced)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return new ArticleOutcome(null, null, raced);
                }

                throw;
            }

            logger.LogInformation("Article {Id} {Event}", id, HistoryEvent.Deleted);
            return new ArticleOutcome(null, null);
        }, cancellationToken);

        return result;
    }
}
