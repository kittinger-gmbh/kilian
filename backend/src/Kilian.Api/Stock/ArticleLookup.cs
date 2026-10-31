using System.Text.Json.Serialization;
using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>The <c>LookupArticle</c> schema: an article as the movement editors list it, with its stock.</summary>
public sealed record LookupArticle(
    Guid Id,
    int ArticleNumber,
    string Name,
    VendorRef Vendor,
    string CategoryDisplayName,
    bool IsActive,
    IReadOnlyList<string> Eans,
    decimal StockTotal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? StockAtLocation);

/// <summary>
/// The <c>ArticleLookupResult</c> schema: <c>kind</c> <c>ean</c> with <c>match</c> or <c>otherVendor</c> (or neither), or <c>text</c> with
/// <c>matches</c> and <c>matchCount</c>.
/// </summary>
public sealed record ArticleLookupResult(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LookupArticle? Match = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LookupArticle? OtherVendor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LookupArticle>? Matches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MatchCount = null);

/// <summary>
/// <c>GET /api/articles/lookup</c> (research R10): one request per Enter in the movement editors. A valid EAN is one seek on
/// <c>ArticleEans</c>; anything else is a text search by article number (exact, listed first) and name (contains, ignoring
/// capitalisation), at most 50 with the total count. Deactivated articles are included and marked. Stock is summed for the returned
/// articles only.
/// </summary>
public static class ArticleLookup
{
    /// <summary>Longest input accepted (contract: <c>maxLength</c> 200).</summary>
    public const int MaxInputLength = 200;

    /// <summary>Matches returned for a text search; <c>matchCount</c> holds the total.</summary>
    public const int MaxMatches = 50;

    public static async Task<IResult> Lookup(HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        var errors = new Dictionary<string, string[]>();

        var input = query["input"].ToString().Trim();
        if (input.Length == 0)
        {
            errors["input"] = ["required"];
        }
        else if (input.Length > MaxInputLength)
        {
            errors["input"] = ["tooLong"];
        }

        var vendorId = ParseGuid(query["vendorId"], "vendorId", errors);
        var locationId = ParseGuid(query["locationId"], "locationId", errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var result = Ean.Normalise(input).Ean is { } ean
            ? await FindEan(db, ean, vendorId, locationId, cancellationToken)
            : await SearchText(db, input, vendorId, locationId, cancellationToken);
        return Results.Ok(result);
    }

    /// <summary>The GUID of a present parameter; an unparsable one is refused with <c>invalidValue</c>.</summary>
    private static Guid? ParseGuid(string? raw, string name, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (Guid.TryParse(raw, out var id))
        {
            return id;
        }

        errors[name] = ["invalidValue"];
        return null;
    }

    private static async Task<ArticleLookupResult> FindEan(KilianDbContext db, string ean, Guid? vendorId, Guid? locationId, CancellationToken cancellationToken)
    {
        // The primary key of ArticleEans: one seek, then the article by its primary key.
        var articleId = await db.ArticleEans.AsNoTracking()
            .Where(e => e.Ean == ean)
            .Select(e => (Guid?)e.ArticleId)
            .FirstOrDefaultAsync(cancellationToken);
        if (articleId is null)
        {
            return new ArticleLookupResult("ean");
        }

        var rows = await Load(db, db.Articles.AsNoTracking().Where(a => a.Id == articleId.Value), locationId, cancellationToken);
        var article = rows.Single();
        if (vendorId is null || article.Vendor.Id == vendorId)
        {
            return new ArticleLookupResult("ean", Match: article);
        }

        return new ArticleLookupResult("ean", OtherVendor: article);
    }

    private static async Task<ArticleLookupResult> SearchText(KilianDbContext db, string input, Guid? vendorId, Guid? locationId, CancellationToken cancellationToken)
    {
        var articles = db.Articles.AsNoTracking();
        if (vendorId is { } vendor)
        {
            articles = articles.Where(a => a.VendorId == vendor);
        }

        // -1 never matches an article number, so a text without digits only ranks by name.
        var number = int.TryParse(input, out var parsed) ? parsed : -1;
        var matching = articles.Where(a => a.ArticleNumber == number || a.Name.Contains(input));
        var matchCount = await matching.CountAsync(cancellationToken);
        var page = await Load(
            db,
            matching.OrderBy(a => a.ArticleNumber == number ? 0 : 1).ThenBy(a => a.Name).ThenBy(a => a.ArticleNumber).Take(MaxMatches),
            locationId,
            cancellationToken);
        return new ArticleLookupResult("text", Matches: page, MatchCount: matchCount);
    }

    /// <summary>The articles with vendor, category (with parent), EANs and their stock; the sums are read for these articles only.</summary>
    private static async Task<IReadOnlyList<LookupArticle>> Load(
        KilianDbContext db,
        IQueryable<Article> articles,
        Guid? locationId,
        CancellationToken cancellationToken)
    {
        var rows = await articles
            .Include(a => a.Vendor)
            .Include(a => a.Category!).ThenInclude(c => c.Parent)
            .Include(a => a.Eans)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        var ids = rows.Select(a => a.Id).ToList();

        var totals = await db.StockEntries.AsNoTracking()
            .Where(e => ids.Contains(e.ArticleId))
            .GroupBy(e => e.ArticleId)
            .Select(g => new { g.Key, Sum = g.Sum(e => e.Delta) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, cancellationToken);
        var atLocation = locationId is { } location
            ? await db.StockEntries.AsNoTracking()
                .Where(e => ids.Contains(e.ArticleId) && e.LocationId == location)
                .GroupBy(e => e.ArticleId)
                .Select(g => new { g.Key, Sum = g.Sum(e => e.Delta) })
                .ToDictionaryAsync(x => x.Key, x => x.Sum, cancellationToken)
            : null;

        return rows.Select(a => new LookupArticle(
            a.Id,
            a.ArticleNumber,
            a.Name,
            VendorRef.From(a.Vendor!),
            CategoryDisplayName.Of(a.Category!.Name, a.Category.Parent?.Name),
            a.IsActive,
            a.Eans.Select(e => e.Ean).OrderBy(e => e, StringComparer.Ordinal).ToList(),
            totals.GetValueOrDefault(a.Id),
            atLocation is null ? null : atLocation.GetValueOrDefault(a.Id)))
            .ToList();
    }
}
