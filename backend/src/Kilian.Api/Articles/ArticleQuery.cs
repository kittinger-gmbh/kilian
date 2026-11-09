using System.Globalization;
using Kilian.Api.Hosting;

namespace Kilian.Api.Articles;

/// <summary>Which articles the status criterion admits.</summary>
public enum ArticleStatusFilter
{
    Active,
    Inactive,
    All,
}

/// <summary>
/// Which articles the stock criterion admits (research R5): any, a total stock above 0 (<c>inStock</c>), a total of 0 (<c>noStock</c>), or a
/// total below 0 (<c>negative</c>, feature 007: a booking may take the stock below 0, research R16).
/// </summary>
public enum ArticleStockFilter
{
    All,
    InStock,
    NoStock,
    Negative,
}

/// <summary>The column the list is ordered by (query parameter <c>sort</c>, feature 008).</summary>
public enum ArticleSortKey
{
    Name,
    Vendor,
    Category,
    SellingPrice,
    Stock,
}

/// <summary>
/// The typed criteria of <c>GET /api/articles</c>. All criteria are combined with AND. <see cref="Ean"/> is the typed pattern (digits and
/// <c>?</c>, each <c>?</c> one digit), not yet translated to SQL wildcards. <see cref="StockLocationId"/> keeps the articles with stock
/// above 0 at that location.
/// </summary>
public sealed record ArticleCriteria(
    string? Search,
    IReadOnlyList<string> NameWords,
    string? ManufacturerNumber,
    Guid? VendorId,
    Guid? CategoryId,
    decimal? SellingPriceFrom,
    decimal? SellingPriceTo,
    decimal? BuyingPriceFrom,
    decimal? BuyingPriceTo,
    string? Ean,
    ArticleStatusFilter Status,
    ArticleStockFilter Stock,
    Guid? StockLocationId,
    int Page,
    ArticleSortKey? Sort = null,
    SortDirection Direction = SortDirection.Asc);

/// <summary>
/// The query string of <c>GET /api/articles</c> (research R4, data-model.md "Validation codes"), parsed once into <see cref="Criteria"/>.
/// Invalid values give field errors in <see cref="Errors"/> instead, and the endpoint answers 400 with them; <see cref="Criteria"/> then holds
/// the valid parts only. An absent or blank parameter counts as absent; a repeated parameter uses its first value.
/// </summary>
/// <remarks>
/// Field errors: <c>q</c> and <c>name</c> <c>tooLong</c> (over 200 characters), <c>name</c> <c>tooManyWords</c> (more than 10 words), <c>manufacturerNumber</c> <c>tooLong</c> (over 50 characters),
/// <c>vendorId</c> and <c>categoryId</c> <c>invalidValue</c> (not a GUID), <c>status</c> <c>invalidValue</c>, <c>page</c> and the price
/// bounds <c>invalidNumber</c> (not a decimal, more than two decimals, or not a whole number for <c>page</c>) and <c>outOfRange</c>
/// (price below 0 or above 99999.99; page below 1), and <c>rangeReversed</c> on the <c>…From</c> field when it is above the <c>…To</c>.
/// <c>ean</c> <c>invalidPattern</c> (more than 13 characters, or anything but digits and <c>?</c>).
/// Price filters accept 0 (article prices may not be 0; a filter may still ask for "from 0"). <c>stock</c> `invalidValue` (not all, inStock, noStock or negative)
/// and <c>stockLocationId</c> `invalidValue` (not a GUID). <c>sort</c> `invalidValue` (not name, vendor, category, sellingPrice or stock) and <c>dir</c> `invalidValue`
/// (not asc or desc; feature 008). The field names are the JSON names.
/// </remarks>
public sealed record ArticleQuery(ArticleCriteria Criteria, IReadOnlyDictionary<string, string[]> Errors)
{
    /// <summary>Longest <c>q</c> and <c>name</c>.</summary>
    public const int TextMaxLength = 200;

    /// <summary>Most words in <c>name</c>.</summary>
    public const int MaxNameWords = 10;

    /// <summary>Largest price bound: the column holds <c>decimal(7,2)</c>.</summary>
    public const decimal MaxPrice = ArticleInput.MaxPrice;

    /// <summary>Longest <c>ean</c> pattern: a full EAN.</summary>
    public const int MaxEanLength = ArticleEan.EanMaxLength;

    public bool IsValid => Errors.Count == 0;

    /// <summary>Parses the query string; never throws.</summary>
    public static ArticleQuery Parse(IQueryCollection query)
    {
        var errors = new Dictionary<string, string[]>();

        var search = Text(query, "q");
        if (search is { Length: > TextMaxLength })
        {
            errors["q"] = ["tooLong"];
        }

        var name = Text(query, "name");
        var nameWords = Words(name);
        if (name is { Length: > TextMaxLength })
        {
            errors["name"] = ["tooLong"];
        }
        else if (nameWords.Count > MaxNameWords)
        {
            errors["name"] = ["tooManyWords"];
        }

        var manufacturerNumber = Text(query, "manufacturerNumber");
        if (manufacturerNumber is { Length: > Article.ManufacturerNumberMaxLength })
        {
            errors["manufacturerNumber"] = ["tooLong"];
            manufacturerNumber = null;
        }

        var vendorId = ParseGuid(query, "vendorId", errors);
        var categoryId = ParseGuid(query, "categoryId", errors);
        var (sellingFrom, sellingTo) = ParseRange(query, "sellingPriceFrom", "sellingPriceTo", errors);
        var (buyingFrom, buyingTo) = ParseRange(query, "buyingPriceFrom", "buyingPriceTo", errors);
        var ean = ParseEan(query, errors);

        var status = ArticleStatusFilter.Active;
        switch (Text(query, "status"))
        {
            case null or "active":
                break;
            case "inactive":
                status = ArticleStatusFilter.Inactive;
                break;
            case "all":
                status = ArticleStatusFilter.All;
                break;
            default:
                errors["status"] = ["invalidValue"];
                break;
        }

        var stock = ArticleStockFilter.All;
        switch (Text(query, "stock"))
        {
            case null or "all":
                break;
            case "inStock":
                stock = ArticleStockFilter.InStock;
                break;
            case "noStock":
                stock = ArticleStockFilter.NoStock;
                break;
            case "negative":
                stock = ArticleStockFilter.Negative;
                break;
            default:
                errors["stock"] = ["invalidValue"];
                break;
        }

        var stockLocationId = ParseGuid(query, "stockLocationId", errors);

        var page = 1;
        if (Text(query, "page") is { } pageText)
        {
            if (!int.TryParse(pageText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out page))
            {
                errors["page"] = ["invalidNumber"];
                page = 1;
            }
            else if (page < 1)
            {
                errors["page"] = ["outOfRange"];
                page = 1;
            }
        }

        ArticleSortKey? sort = null;
        switch (Text(query, "sort"))
        {
            case null:
                break;
            case "name":
                sort = ArticleSortKey.Name;
                break;
            case "vendor":
                sort = ArticleSortKey.Vendor;
                break;
            case "category":
                sort = ArticleSortKey.Category;
                break;
            case "sellingPrice":
                sort = ArticleSortKey.SellingPrice;
                break;
            case "stock":
                sort = ArticleSortKey.Stock;
                break;
            default:
                errors["sort"] = ["invalidValue"];
                break;
        }

        if (!SortDirections.TryParse(Text(query, "dir"), out var direction))
        {
            errors["dir"] = ["invalidValue"];
        }

        var criteria = new ArticleCriteria(search, nameWords, manufacturerNumber, vendorId, categoryId, sellingFrom, sellingTo, buyingFrom, buyingTo, ean, status, stock, stockLocationId, page, sort, direction);
        return new ArticleQuery(criteria, errors);
    }

    /// <summary>The trimmed value, or <c>null</c> when absent or blank.</summary>
    private static string? Text(IQueryCollection query, string key) =>
        query.TryGetValue(key, out var values) && values.FirstOrDefault()?.Trim() is { Length: > 0 } text ? text : null;

    /// <summary>The whitespace-separated words, in order.</summary>
    private static IReadOnlyList<string> Words(string? text) =>
        text is null ? [] : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static Guid? ParseGuid(IQueryCollection query, string key, Dictionary<string, string[]> errors)
    {
        if (Text(query, key) is not { } text)
        {
            return null;
        }

        if (Guid.TryParse(text, out var id))
        {
            return id;
        }

        errors[key] = ["invalidValue"];
        return null;
    }

    /// <summary>Both bounds of a price range. A bound is dropped when it is invalid, and <c>rangeReversed</c> is reported on <paramref name="fromKey"/>.</summary>
    private static (decimal? From, decimal? To) ParseRange(IQueryCollection query, string fromKey, string toKey, Dictionary<string, string[]> errors)
    {
        var from = ParsePrice(query, fromKey, errors);
        var to = ParsePrice(query, toKey, errors);
        if (from is { } low && to is { } high && low > high)
        {
            errors[fromKey] = ["rangeReversed"];
        }

        return (from, to);
    }

    /// <summary>The EAN pattern: 1 to 13 characters, each a digit or <c>?</c>; anything else is <c>invalidPattern</c>.</summary>
    private static string? ParseEan(IQueryCollection query, Dictionary<string, string[]> errors)
    {
        if (Text(query, "ean") is not { } pattern)
        {
            return null;
        }

        if (pattern.Length > MaxEanLength || !pattern.All(c => char.IsAsciiDigit(c) || c == '?'))
        {
            errors["ean"] = ["invalidPattern"];
            return null;
        }

        return pattern;
    }

    /// <summary>0 to 99999.99 with at most two decimal places, or a field error.</summary>
    private static decimal? ParsePrice(IQueryCollection query, string key, Dictionary<string, string[]> errors)
    {
        if (Text(query, key) is not { } text)
        {
            return null;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            errors[key] = ["invalidNumber"];
            return null;
        }

        // The range is checked before the decimals, so the multiplication below cannot overflow.
        if (value is < 0 or > MaxPrice)
        {
            errors[key] = ["outOfRange"];
            return null;
        }

        if (value * 100 % 1 != 0)
        {
            errors[key] = ["invalidNumber"];
            return null;
        }

        return value;
    }
}
