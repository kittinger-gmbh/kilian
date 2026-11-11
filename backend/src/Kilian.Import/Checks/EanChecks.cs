using Kilian.Api.Articles;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;

namespace Kilian.Import.Checks;

/// <summary>
/// EAN rules for the import (data-model "Checks", research R7): an EAN that <see cref="Ean.Normalise"/> rejects is blocking, and one
/// normalised EAN on articles of different merge groups is blocking. The normalisation is kilian's own (not copied).
/// </summary>
public static class EanChecks
{
    /// <summary>
    /// Normalises an EAN of the old system with kilian's rules. Surrounding spaces are ignored; empty means no EAN.
    /// </summary>
    /// <param name="ean">The EAN as stored; may be null.</param>
    /// <returns>The normalised EAN, or null when there is none or it is invalid.</returns>
    public static string? Normalise(string? ean)
    {
        var trimmed = ean?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : Ean.Normalise(trimmed).Ean;
    }

    /// <summary>
    /// Runs the EAN checks. Adds <c>eanInvalid</c> for every EAN that does not normalise, and <c>eanShared</c> for every normalised EAN
    /// carried by articles of more than one merge group. Articles missing from <paramref name="articleGroupMap"/> form their own group.
    /// </summary>
    /// <param name="articles">The old articles.</param>
    /// <param name="articleGroupMap">Old article id to the old id of its surviving article (see <see cref="ArticleMerge.GroupOfArticle"/>).</param>
    /// <param name="findings">Receives the findings.</param>
    public static void Run(IReadOnlyList<LegacyArticle> articles, IReadOnlyDictionary<int, int> articleGroupMap, Findings findings)
    {
        var order = new List<string>();
        var carriers = new Dictionary<string, List<LegacyArticle>>(StringComparer.Ordinal);

        foreach (var article in articles)
        {
            var raw = article.Ean?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            var result = Ean.Normalise(raw);
            if (result.Ean is null)
            {
                findings.Add(new Finding(
                    FindingSeverity.Blocking,
                    "eanInvalid",
                    [article.OldId],
                    TextCleaner.Clean(article.Name).Text,
                    raw,
                    Reason(result.Error),
                    ArticleLevel: true));
                continue;
            }

            if (!carriers.TryGetValue(result.Ean, out var list))
            {
                list = [];
                carriers[result.Ean] = list;
                order.Add(result.Ean);
            }

            list.Add(article);
        }

        foreach (var ean in order)
        {
            var list = carriers[ean];
            var groupCount = list.Select(article => articleGroupMap.GetValueOrDefault(article.OldId, article.OldId)).Distinct().Count();
            if (groupCount > 1)
            {
                var articleList = string.Join("; ", list.Select(article => $"Nr. {article.OldId} \"{TextCleaner.Clean(article.Name).Text}\""));
                findings.Add(new Finding(
                    FindingSeverity.Blocking,
                    "eanShared",
                    list.Select(article => article.OldId).ToList(),
                    null,
                    ean,
                    $"Die EAN steht auf Artikeln, die nicht zusammengeführt werden: {articleList}.",
                    ArticleLevel: true));
            }
        }
    }

    private static string Reason(string? error) => error switch
    {
        "invalidFormat" => "Die EAN enthält andere Zeichen als Ziffern.",
        "invalidLength" => "Die EAN hat keine gültige Länge (8, 12 oder 13 Ziffern).",
        "invalidCheckDigit" => "Die Prüfziffer der EAN stimmt nicht.",
        _ => "Die EAN ist ungültig.",
    };
}
