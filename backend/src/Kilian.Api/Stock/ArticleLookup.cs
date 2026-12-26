using System.Text.Json.Serialization;
using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Vendors;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// The <c>LookupArticle</c> schema: an article as the movement editors list it, with its stock. <see cref="SellingPrice"/> is the VK
/// brutto the register adds to a basket (feature 010, research R9); <c>null</c> when the article has none.
/// <see cref="CustomerDiscountEligible"/> is <c>false</c> when its category or its parent is marked "Kein Kundenrabatt" (feature 015, FR-027a, R11).
/// <see cref="IsCommission"/> marks a commission article (feature 017): without a stored price the till asks for one.
/// </summary>
public sealed record LookupArticle(
    Guid Id,
    string Name,
    string? ManufacturerNumber,
    VendorRef Vendor,
    string CategoryDisplayName,
    bool IsActive,
    IReadOnlyList<string> Eans,
    string? MainEan,
    decimal? SellingPrice,
    decimal StockTotal,
    bool CustomerDiscountEligible,
    bool IsCommission,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? StockAtLocation);

/// <summary>
/// The <c>ArticleLookupResult</c> schema: <c>kind</c> <c>ean</c> with <c>match</c> or <c>otherVendor</c> (or neither), <c>invalidEan</c>
/// (digits of EAN length whose check digit is wrong; nothing else is set), or <c>text</c> with <c>matches</c> and <c>matchCount</c>.
/// </summary>
public sealed record ArticleLookupResult(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LookupArticle? Match = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LookupArticle? OtherVendor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LookupArticle>? Matches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MatchCount = null);

/// <summary>
/// <c>GET /api/articles/lookup</c> (research R10): one request per Enter in the movement editors. A valid EAN is one seek on
/// <c>ArticleEans</c>. Digits of EAN length (8, 12 or 13, spaces and hyphens removed) with a wrong check digit are <c>invalidEan</c>
/// and not searched. Anything else is a text search by name or manufacturer number (both contains, ignoring
/// capitalisation; an exact manufacturer number is listed first, then by name), at most 20 with the total count, and only from 3 characters on (C14). Deactivated articles are included and marked (C13). Stock is summed for the returned articles only.
/// <c>mode=text</c> skips the EAN classification: the input is always a text search (after an EAN without a match, research R10 / C5).
/// </summary>
public static class ArticleLookup
{
    /// <summary>Longest input accepted (contract: <c>maxLength</c> 200).</summary>
    public const int MaxInputLength = 200;

    /// <summary>Matches returned for a text search; <c>matchCount</c> holds the total.</summary>
    public const int MaxMatches = 20;

    /// <summary>Shortest text accepted for a text lookup (after trimming); an EAN is unaffected.</summary>
    public const int MinTextLength = 3;

    /// <summary>The <c>mode</c> values: <c>auto</c> (EAN or text, the default) and <c>text</c> (always a text search).</summary>
    private const string ModeAuto = "auto";
    private const string ModeText = "text";

    /// <summary>The answer of <see cref="LookupAsync"/>: the result, or the validation refusal.</summary>
    internal sealed record Outcome(ArticleLookupResult? Result, DomainRefusal? Refusal = null);

    internal static async Task<Outcome> LookupAsync(IQueryCollection query, KilianDbContext db, CancellationToken cancellationToken)
    {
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

        var mode = ParseMode(query["mode"], errors);
        var vendorId = ParseGuid(query["vendorId"], "vendorId", errors);
        var locationId = ParseGuid(query["locationId"], "locationId", errors);
        if (errors.Count > 0)
        {
            return new Outcome(null, DomainRefusal.Validation(errors.ToDictionary(e => e.Key, e => e.Value)));
        }

        // Text mode is never an EAN: a valid EAN or one with a wrong check digit is searched by name and manufacturer number.
        var normalised = mode == ModeText ? null : Ean.Normalise(input);
        var isText = normalised is null || (normalised.Ean is null && normalised.Error != "invalidCheckDigit");
        if (isText && input.Length < MinTextLength)
        {
            return new Outcome(null, DomainRefusal.Validation(new Dictionary<string, string[]> { ["input"] = ["tooShort"] }));
        }

        var result = normalised?.Ean is { } ean
            ? await FindEan(db, ean, vendorId, locationId, cancellationToken)
            // Only digits of EAN length reach the check digit (see Ean.Normalise), so a wrong check digit is an EAN that is not searched.
            : normalised?.Error == "invalidCheckDigit"
                ? new ArticleLookupResult("invalidEan")
                : await SearchText(db, input, vendorId, locationId, cancellationToken);
        return new Outcome(result);
    }

    /// <summary>The <c>mode</c> parameter: absent or empty is <c>auto</c>; any other value than <c>auto</c> or <c>text</c> is refused.</summary>
    private static string ParseMode(string? raw, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ModeAuto;
        }

        if (raw is ModeAuto or ModeText)
        {
            return raw;
        }

        errors["mode"] = ["invalidValue"];
        return ModeAuto;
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

        var matching = articles.Where(a => a.Name.Contains(input) || (a.ManufacturerNumber != null && a.ManufacturerNumber.Contains(input)));
        var matchCount = await matching.CountAsync(cancellationToken);

        var page = await Load(
            db,
            matching.OrderBy(a => a.ManufacturerNumber == input ? 0 : 1).ThenBy(a => a.Name).ThenBy(a => a.Id).Take(MaxMatches),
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

        var totals = await ArticleStock.TotalsAsync(db, ids, cancellationToken);
        var atLocation = locationId is { } location
            ? await ArticleStock.AtLocationAsync(db, ids, location, cancellationToken)
            : null;

        return rows.Select(a => new LookupArticle(
            a.Id,
            a.Name,
            a.ManufacturerNumber,
            VendorRef.From(a.Vendor!),
            CategoryDisplayName.Of(a.Category!.Name, a.Category.Parent?.Name),
            a.IsActive,
            a.Eans.Select(e => e.Ean).OrderBy(e => e, StringComparer.Ordinal).ToList(),
            a.Eans.FirstOrDefault(e => e.IsMain)?.Ean,
            a.SellingPrice,
            totals.GetValueOrDefault(a.Id),
            // Feature 015 (FR-027a, research R11): the category or its parent may be marked "Kein Kundenrabatt".
            CustomerDiscountRule.IsEligible(a.Category!),
            CommissionCategory.IsCommission(a.Category!),
            atLocation is null ? null : atLocation.GetValueOrDefault(a.Id)))
            .ToList();
    }
}
