using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.TaxRates;
using Kilian.Api.Vendors;
using Kilian.Import.Mapping;
using Kilian.Import.Report;

namespace Kilian.Import.Target;

/// <summary>
/// Writes the master data plan into the target inside the open transaction (research R9). The order follows the foreign keys: tax
/// rates, proceeds accounts, vendors, categories (parents first), articles with their EANs. Every record gets one <c>Created</c> history
/// entry by the import actor at <paramref name="importedAt"/> (FR-014), built with the kind's own snapshot helper.
/// </summary>
/// <remarks>
/// The snapshot helpers read navigation properties (tax rate, proceeds account, parent, vendor, category). They are set on separate
/// snapshot objects that are never tracked, so the saved entities keep their navigations empty and EF inserts only the rows of the
/// plan; the change tracker is cleared after every chunk.
/// </remarks>
public static class MasterDataWriter
{
    /// <summary>The number of tracked entities after which the context is saved and cleared (research R9).</summary>
    public const int ChunkSize = 2000;

    /// <summary>Writes the plan.</summary>
    /// <param name="plan">The plan to write.</param>
    /// <param name="context">The context whose transaction is open; the caller commits or rolls back.</param>
    /// <param name="importedAt">The time of the import action, used for every history entry.</param>
    /// <param name="cancellationToken">Cancels the writes.</param>
    /// <param name="progress">Receives a line each time a chunk of articles has been saved; null for none.</param>
    public static async Task WriteAsync(
        MasterDataPlan plan,
        KilianDbContext context,
        DateTimeOffset importedAt,
        CancellationToken cancellationToken,
        Action<string>? progress = null)
    {
        var chunk = new Chunk(context, cancellationToken);

        foreach (var planned in plan.TaxRates)
        {
            var rate = new TaxRate
            {
                Id = planned.Id,
                Percentage = planned.Percentage,
                IsActive = true,
                RksvCategory = RksvCategoryOf(planned.Percentage),
            };
            context.TaxRates.Add(rate);
            context.HistoryEntries.Add(Created(HistoryEntityType.TaxRate, rate.Id, TaxRateHistory.Created(rate), importedAt));
            await chunk.AddedAsync(2);
        }

        var accountById = new Dictionary<Guid, ProceedsAccount>();
        foreach (var planned in plan.Accounts)
        {
            var account = new ProceedsAccount
            {
                Id = planned.Id,
                AccountNumber = checked((short)planned.AccountNumber),
                Name = planned.Name,
                TaxRateId = planned.TaxRateId,
                IsActive = true,
            };
            accountById[planned.Id] = account;
            context.ProceedsAccounts.Add(account);

            var snapshot = new ProceedsAccount
            {
                Id = planned.Id,
                AccountNumber = account.AccountNumber,
                Name = planned.Name,
                TaxRateId = planned.TaxRateId,
                TaxRate = new TaxRate { Id = planned.TaxRateId, Percentage = planned.TaxRatePercentage },
                IsActive = true,
            };
            context.HistoryEntries.Add(Created(HistoryEntityType.ProceedsAccount, account.Id, ProceedsAccountHistory.Created(snapshot), importedAt));
            await chunk.AddedAsync(2);
        }

        foreach (var planned in plan.Vendors)
        {
            var vendor = new Vendor
            {
                Id = planned.Id,
                Name = planned.Name,
                CalculationFactor = planned.Factor ?? throw new InvalidOperationException($"Der Lieferant \"{planned.Name}\" hat keinen Faktor."),
                IsActive = true,
            };
            context.Vendors.Add(vendor);
            context.HistoryEntries.Add(Created(HistoryEntityType.Vendor, vendor.Id, VendorHistory.Created(vendor), importedAt));
            await chunk.AddedAsync(2);
        }

        foreach (var planned in plan.Categories)
        {
            var category = new Category
            {
                Id = planned.Id,
                Name = planned.Name,
                ParentId = planned.ParentId,
                ProceedsAccountId = planned.ProceedsAccountId,
                IsActive = true,
            };
            context.Categories.Add(category);

            var account = accountById[planned.ProceedsAccountId];
            var snapshot = new Category
            {
                Id = planned.Id,
                Name = planned.Name,
                ParentId = planned.ParentId,
                Parent = planned.ParentId is { } parentId ? new Category { Id = parentId, Name = planned.ParentName! } : null,
                ProceedsAccountId = planned.ProceedsAccountId,
                ProceedsAccount = new ProceedsAccount { Id = account.Id, AccountNumber = account.AccountNumber, Name = account.Name },
                IsActive = true,
            };
            context.HistoryEntries.Add(Created(HistoryEntityType.Category, category.Id, CategoryHistory.Created(snapshot), importedAt));
            await chunk.AddedAsync(2);
        }

        progress?.Invoke($"Steuersätze, Konten, Lieferanten und Kategorien geschrieben; schreibe {ReportFormat.Count(plan.Articles.Count)} Artikel");
        var articlesDone = 0;
        foreach (var planned in plan.Articles)
        {
            var article = new Article
            {
                Id = planned.Id,
                Name = planned.Name,
                ManufacturerNumber = planned.ManufacturerNumber,
                VendorId = planned.VendorId,
                CategoryId = planned.CategoryId,
                BuyingPrice = planned.BuyingPrice,
                SellingPrice = planned.SellingPrice,
                IsActive = true,
            };
            context.Articles.Add(article);

            var eans = planned.Eans.Select((ean, index) => new ArticleEan { Ean = ean, ArticleId = planned.Id, IsMain = index == 0 }).ToList();
            foreach (var ean in eans)
            {
                context.ArticleEans.Add(ean);
            }

            var snapshot = new Article
            {
                Id = planned.Id,
                Name = planned.Name,
                ManufacturerNumber = planned.ManufacturerNumber,
                VendorId = planned.VendorId,
                Vendor = new Vendor { Id = planned.VendorId, Name = planned.VendorName },
                CategoryId = planned.CategoryId,
                Category = new Category
                {
                    Id = planned.CategoryId,
                    Name = planned.CategoryName,
                    Parent = planned.CategoryParentName is { } parentName ? new Category { Name = parentName } : null,
                },
                BuyingPrice = planned.BuyingPrice,
                SellingPrice = planned.SellingPrice,
                IsActive = true,
                Eans = eans,
            };
            context.HistoryEntries.Add(Created(HistoryEntityType.Article, article.Id, ArticleHistory.Created(snapshot), importedAt));
            articlesDone++;
            if (await chunk.AddedAsync(2 + eans.Count))
            {
                progress?.Invoke(ProgressLine("Artikel", articlesDone, plan.Articles.Count));
            }
        }

        await chunk.FlushAsync();
    }

    /// <summary>A progress line such as <c>Artikel 4.000 von 9.123 (44 %)</c>.</summary>
    internal static string ProgressLine(string kind, int done, int total) =>
        $"{kind} {ReportFormat.Count(done)} von {ReportFormat.Count(total)} ({(total == 0 ? 100 : done * 100 / total)} %)";

    private static HistoryEntry Created(HistoryEntityType entityType, Guid entityId, IReadOnlyList<HistoryChange> changes, DateTimeOffset importedAt) =>
        ImportActor.NewEntry(entityType, entityId, HistoryEvent.Created, changes, importedAt);

    /// <summary>
    /// The RKSV rate category of an imported Austrian tax rate (feature 012, research R16), as the Fiscalization migration maps
    /// existing rates: 20 → normal, 10 → reduced 1, 13 → reduced 2, 0 → zero. Any other rate gets none and must be set by an Admin.
    /// </summary>
    public static RksvCategory? RksvCategoryOf(int percentage) => percentage switch
    {
        20 => RksvCategory.Normal,
        10 => RksvCategory.Reduced1,
        13 => RksvCategory.Reduced2,
        0 => RksvCategory.Zero,
        _ => null,
    };
}
