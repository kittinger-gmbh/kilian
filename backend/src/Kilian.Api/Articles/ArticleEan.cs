namespace Kilian.Api.Articles;

/// <summary>An EAN of an article (8 or 13 digits). Table <c>ArticleEans</c>. The EAN itself is the primary key, so it is unique across all articles.</summary>
public sealed class ArticleEan
{
    public const int EanMaxLength = 13;

    /// <summary>Normalised digits: 8 or 13 characters, UPC-A stored with a leading <c>0</c>.</summary>
    public string Ean { get; set; } = "";

    public Guid ArticleId { get; set; }

    public Article? Article { get; set; }

    /// <summary>Computed and persisted by the database: 13 digits starting with <c>2100000</c>. Never written by the application.</summary>
    public bool IsCustom { get; private set; }

    /// <summary>
    /// Computed and persisted by the database: empty for a custom EAN, the EAN itself otherwise. Only there so that a unique index on
    /// <c>(ArticleId, CustomSlot)</c> allows one custom EAN per article, because SQL Server cannot filter an index on a computed column.
    /// </summary>
    public string CustomSlot { get; private set; } = "";
}
