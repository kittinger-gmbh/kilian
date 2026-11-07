namespace Kilian.Api.Inventory;

/// <summary>One counted article of a run, with the valuation used for it. Table <c>InventoryEntries</c>.</summary>
public sealed class InventoryEntry
{
    /// <summary>Created by the client (research R5), so a repeated request with the same id is recognised.</summary>
    public Guid Id { get; set; }

    public Guid RunId { get; set; }

    public Guid ArticleId { get; set; }

    /// <summary>Greater than 0 and at most 99999.999, three decimal places.</summary>
    public decimal Quantity { get; set; }

    /// <summary>The valuation of the counted unit, 0.00 to 99999.99, two decimal places.</summary>
    public decimal Valuation { get; set; }

    /// <summary>True when saved with a valuation other than the article's default and without "Bewertung merken" (research R6).</summary>
    public bool IsValuationAdjusted { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedById { get; set; } = "";

    public string CreatedByName { get; set; } = "";

    public DateTimeOffset LastChangedAt { get; set; }

    public string LastChangedById { get; set; } = "";

    public string LastChangedByName { get; set; } = "";

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
