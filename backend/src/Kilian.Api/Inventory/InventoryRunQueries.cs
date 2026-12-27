using System.Globalization;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Inventory;

/// <summary>
/// The read models of the inventory runs: the run with its totals and movement, the inputs of the evaluation of an open and of a booked
/// run, the ledger deltas after the Stichzeitpunkt and the evaluation query string (research R2, R7, R8, R9).
/// </summary>
internal static class InventoryRunQueries
{
    internal static async Task<InventoryRunDetails?> ReadDetailsAsync(KilianDbContext db, Guid id, bool showActor, TimeProvider time, ShopClock shop, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var run = await db.InventoryRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (run is null)
        {
            return null;
        }

        var location = await InventoryQuery.LocationAsync(db, run.LocationId, cancellationToken);
        var totals = (await InventoryQuery.TotalsAsync(db, [id], cancellationToken)).GetValueOrDefault(id, InventoryTotals.None);
        MovementRef? movement = null;
        if (run.MovementId is { } movementId)
        {
            var row = await db.StockMovements.AsNoTracking().Where(m => m.Id == movementId)
                .Select(m => new { m.Id, m.Type, m.Status, m.CreatedAt, m.EffectiveAt, m.InventoryRunId })
                .FirstOrDefaultAsync(cancellationToken);
            if (row is not null)
            {
                var runRef = (await InventoryRunRef.LoadAsync(db, [row.InventoryRunId], cancellationToken)).GetValueOrDefault(run.Id);
                movement = MovementRef.Of(row.Id, row.Type, row.Status, row.CreatedAt, row.EffectiveAt, runRef);
            }
        }

        return InventoryRunDetails.From(run, location, totals, movement, showActor, time.GetUtcNow(), shop);
    }

    /// <summary>
    /// The inputs of the evaluation of a run that is not booked (research R2, R7): the stock at min(now, Stichzeitpunkt) of the location, the
    /// counts of the run and the article data of their union.
    /// </summary>
    internal static async Task<(IReadOnlyList<EvaluationArticle> Articles, IReadOnlyList<StockSum> Stock, IReadOnlyList<CountedSum> Counted)> OpenEvaluationInputAsync(
        KilianDbContext db,
        InventoryRun run,
        bool passed,
        CancellationToken cancellationToken)
    {
        // Stock at min(now, Stichzeitpunkt) (research R2): before the cutoff every ledger row counts (nothing is effective in the future), so
        // the maintained per-location sums of the indexed view are enough; from the cutoff on the ledger rows before it are summed.
        List<StockSum> stock;
        if (passed)
        {
            var cutoff = run.CutoffAt;
            stock = (await db.StockEntries.AsNoTracking()
                    .Where(e => e.LocationId == run.LocationId && e.EffectiveAt < cutoff)
                    .GroupBy(e => e.ArticleId)
                    .Select(g => new { ArticleId = g.Key, Stock = g.Sum(e => e.Delta) })
                    .ToListAsync(cancellationToken))
                .Where(s => s.Stock != 0)
                .Select(s => new StockSum(s.ArticleId, s.Stock))
                .ToList();
        }
        else
        {
            stock = (await db.ArticleLocationStocks.AsNoTracking()
                    .Where(s => s.LocationId == run.LocationId && s.Quantity != 0)
                    .Select(s => new { s.ArticleId, s.Quantity })
                    .ToListAsync(cancellationToken))
                .Select(s => new StockSum(s.ArticleId, s.Quantity))
                .ToList();
        }

        var counted = (await db.InventoryEntries.AsNoTracking()
                .Where(e => e.RunId == run.Id)
                .GroupBy(e => new { e.ArticleId, e.Valuation, e.IsValuationAdjusted })
                .Select(g => new { g.Key.ArticleId, Valuation = g.Key.Valuation, IsAdjusted = g.Key.IsValuationAdjusted, Counted = g.Sum(e => e.Quantity), Value = g.Sum(e => e.Quantity * e.Valuation) })
                .ToListAsync(cancellationToken))
            .Select(c => new CountedSum(c.ArticleId, c.Valuation, c.IsAdjusted, c.Counted, c.Value))
            .ToList();

        var wanted = stock.Select(s => s.ArticleId).Concat(counted.Select(c => c.ArticleId)).ToHashSet();

        // The article data is read with semi-joins against the run's own entries and the location's ledger instead of an id list (a list
        // becomes OPENJSON with a bad cardinality estimate); the superset is narrowed to the wanted articles in memory. Only the columns
        // shown are read.
        var runId = run.Id;
        var locationId = run.LocationId;
        var candidates = passed
            ? db.Articles.Where(a =>
                db.InventoryEntries.Any(e => e.RunId == runId && e.ArticleId == a.Id)
                // A pair has a view row exactly when it has ledger rows; the view is far smaller than the location's ledger.
                || db.ArticleLocationStocks.Any(s => s.LocationId == locationId && s.ArticleId == a.Id))
            : db.Articles.Where(a =>
                db.InventoryEntries.Any(e => e.RunId == runId && e.ArticleId == a.Id)
                || db.ArticleLocationStocks.Any(s => s.LocationId == locationId && s.ArticleId == a.Id && s.Quantity != 0));
        // Commission articles (feature 017), the only ones without a buying price, are not part of an Inventur.
        var articles = (await candidates.AsNoTracking()
                .Where(a => a.BuyingPrice != null)
                .Select(a => new EvaluationArticle(a.Id, a.Name, a.ManufacturerNumber, a.IsActive, a.VendorId, a.Vendor!.Name, a.Vendor.CalculationFactor, a.Valuation, a.BuyingPrice!.Value, new List<string>()))
                .ToListAsync(cancellationToken))
            .Where(a => wanted.Contains(a.Id))
            .ToList();

        var eansByArticle = (await db.ArticleEans.AsNoTracking()
            .Where(e => candidates.Any(a => a.Id == e.ArticleId))
            .Select(e => new { e.ArticleId, e.Ean, e.IsMain, e.AddedOrder })
            .ToListAsync(cancellationToken))
            .Where(e => wanted.Contains(e.ArticleId))
            .GroupBy(e => e.ArticleId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.OrderByDescending(e => e.IsMain).ThenBy(e => e.AddedOrder).Select(e => e.Ean).ToList());
        articles = articles.Select(a => a with { Eans = eansByArticle.GetValueOrDefault(a.Id) ?? [] }).ToList();

        return (articles, stock, counted);
    }

    /// <summary>
    /// The ledger deltas of the given articles at the run's location from the Stichzeitpunkt on, in one query ordered by effective time and id
    /// (research R8). An article without later movements has no entry.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<decimal>>> LaterDeltasAsync(
        KilianDbContext db,
        InventoryRun run,
        IReadOnlyList<Guid> articleIds,
        CancellationToken cancellationToken)
    {
        var byArticle = new Dictionary<Guid, IReadOnlyList<decimal>>();
        if (articleIds.Count == 0)
        {
            return byArticle;
        }

        var deltas = await db.StockEntries.AsNoTracking()
            .Where(e => e.LocationId == run.LocationId && e.EffectiveAt >= run.CutoffAt && articleIds.Contains(e.ArticleId))
            .OrderBy(e => e.EffectiveAt).ThenBy(e => e.Id)
            .Select(e => new { e.ArticleId, e.Delta })
            .ToListAsync(cancellationToken);
        foreach (var group in deltas.GroupBy(d => d.ArticleId))
        {
            byArticle[group.Key] = group.Select(d => d.Delta).ToList();
        }

        return byArticle;
    }

    /// <summary>A booked run: the frozen booking lines (research R9) go through the same view, filters and paging.</summary>
    internal static async Task<InventoryEvaluationResponse> FrozenEvaluationAsync(KilianDbContext db, InventoryRun run, EvaluationCriteria criteria, int page, ShopClock shop, CancellationToken cancellationToken)
    {
        var lines = await db.InventoryBookingLines.AsNoTracking().Include(l => l.Valuations).Where(l => l.RunId == run.Id).ToListAsync(cancellationToken);
        var articles = lines.Select(l => new EvaluationArticle(
            l.ArticleId,
            l.ArticleName,
            l.ManufacturerNumber,
            true,
            l.VendorId ?? Guid.Empty,
            l.VendorName,
            l.CalculationFactor,
            l.ValueBasis == ValueBasis.Valuation ? l.UnitValue : null,
            l.ValueBasis == ValueBasis.Valuation ? 0m : l.UnitValue,
            l.Eans.Length == 0 ? [] : l.Eans.Split(','))).ToList();
        var stock = lines.Select(l => new StockSum(l.ArticleId, l.StockBefore)).ToList();
        var counted = lines.SelectMany(l => l.Valuations.OrderBy(v => v.Position).Select(v => new CountedSum(l.ArticleId, v.UnitValue, v.IsAdjusted, v.Counted, v.CountedValue))).ToList();

        var result = InventoryEvaluation.Compute(articles, stock, counted, criteria, page);
        return InventoryEvaluationResponse.From(result, shop.ToShopTime(run.CutoffAt - TimeSpan.FromTicks(1)), false, frozen: true);
    }

    /// <summary>Reads view, filters and page; every field that cannot be read or that is out of range is refused with its code.</summary>
    internal static bool TryReadEvaluationQuery(IQueryCollection query, out EvaluationCriteria criteria, out int page, out Dictionary<string, string[]> errors)
    {
        var found = new Dictionary<string, string[]>();
        errors = found;
        var view = EvaluationView.All;
        var text = query["view"].ToString();
        if (text.Length > 0)
        {
            switch (text)
            {
                case "all": break;
                case "differences": view = EvaluationView.Differences; break;
                case "missing": view = EvaluationView.Missing; break;
                default: found["view"] = ["invalidValue"]; break;
            }
        }

        Guid? vendorId = null;
        text = query["vendorId"].ToString();
        if (text.Length > 0)
        {
            if (Guid.TryParse(text, out var parsed))
            {
                vendorId = parsed;
            }
            else
            {
                found["vendorId"] = ["invalidValue"];
            }
        }

        ValueBasis? basis = null;
        text = query["valueBasis"].ToString();
        if (text.Length > 0)
        {
            switch (text)
            {
                case "valuation": basis = ValueBasis.Valuation; break;
                case "buyingPrice": basis = ValueBasis.BuyingPrice; break;
                default: found["valueBasis"] = ["invalidValue"]; break;
            }
        }

        decimal? Number(string name, string code)
        {
            var value = query[name].ToString();
            if (value.Length == 0)
            {
                return null;
            }

            if (decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }

            found[name] = [code];
            return null;
        }

        var factor = Number("calculationFactor", "invalidValue");
        var stockFrom = Number("stockFrom", "invalidNumber");
        var stockTo = Number("stockTo", "invalidNumber");
        var countedFrom = Number("countedFrom", "invalidNumber");
        var countedTo = Number("countedTo", "invalidNumber");
        var differenceFrom = Number("differenceFrom", "invalidNumber");
        var differenceTo = Number("differenceTo", "invalidNumber");

        page = 1;
        text = query["page"].ToString();
        if (text.Length > 0 && !int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out page))
        {
            found["page"] = ["invalidNumber"];
            page = 1;
        }

        EvaluationSortKey? sort = null;
        text = query["sort"].ToString().Trim();
        if (text.Length > 0)
        {
            switch (text)
            {
                case "article": sort = EvaluationSortKey.Article; break;
                case "vendor": sort = EvaluationSortKey.Vendor; break;
                case "factor": sort = EvaluationSortKey.Factor; break;
                case "value": sort = EvaluationSortKey.Value; break;
                case "stock": sort = EvaluationSortKey.Stock; break;
                case "counted": sort = EvaluationSortKey.Counted; break;
                case "difference": sort = EvaluationSortKey.Difference; break;
                default: found["sort"] = ["invalidValue"]; break;
            }
        }

        if (!SortDirections.TryParse(query["dir"].ToString(), out var direction))
        {
            found["dir"] = ["invalidValue"];
        }

        var article = query["article"].ToString();
        criteria = new EvaluationCriteria(view, article.Length > 0 ? article : null, vendorId, factor, basis, stockFrom, stockTo, countedFrom, countedTo, differenceFrom, differenceTo, sort, direction);

        foreach (var (field, code) in InventoryEvaluation.Validate(criteria, page))
        {
            found.TryAdd(field, [code]);
        }

        return found.Count == 0;
    }
}
