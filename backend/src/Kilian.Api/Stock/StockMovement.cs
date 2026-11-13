namespace Kilian.Api.Stock;

/// <summary>A stock movement: a delivery, transfer or correction (Lagerbewegung). Table <c>StockMovements</c>.</summary>
public sealed class StockMovement
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public MovementType Type { get; set; }

    public MovementStatus Status { get; set; } = MovementStatus.Draft;

    public Guid? ReasonId { get; set; }

    public Guid? VendorId { get; set; }

    public Guid? SourceLocationId { get; set; }

    public Guid? DestinationLocationId { get; set; }

    /// <summary>Set on a revert draft: the finalized movement it reverts.</summary>
    public Guid? RevertsMovementId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedById { get; set; } = "";

    public string CreatedByName { get; set; } = "";

    public DateTimeOffset LastChangedAt { get; set; }

    public string LastChangedById { get; set; } = "";

    public string LastChangedByName { get; set; } = "";

    public DateTimeOffset? FinalizedAt { get; set; }

    public string? FinalizedByName { get; set; }

    /// <summary>The effective time (research R3): the finalization time, or the booking time of an inventory. <c>null</c> for drafts.</summary>
    public DateTimeOffset? EffectiveAt { get; set; }

    /// <summary>Set on the correction that an inventory booking created; at most one per run.</summary>
    public Guid? InventoryRunId { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];

    public List<StockMovementLocation> Locations { get; set; } = [];

    public List<StockMovementLine> Lines { get; set; } = [];
}

/// <summary>The kind of a movement. Stored as <c>tinyint</c>; set on create, never changed.</summary>
public enum MovementType : byte
{
    Delivery = 1,
    Transfer = 2,
    Correction = 3,

    /// <summary>A sale or cancellation at a register (feature 010); created finalized, never a draft, not revertable.</summary>
    Sale = 4,
}

/// <summary>The state of a movement. Stored as <c>tinyint</c>.</summary>
public enum MovementStatus : byte
{
    Draft = 1,
    Finalized = 2,
}

/// <summary>How a correction line was entered (FR-033). Stored as <c>tinyint</c>.</summary>
public enum EnteredAs : byte
{
    Change = 1,
    NewCount = 2,
}

/// <summary>A destination location of a delivery (FR-031). Table <c>StockMovementLocations</c>.</summary>
public sealed class StockMovementLocation
{
    public Guid MovementId { get; set; }

    public Guid LocationId { get; set; }

    /// <summary>Order of the columns in the editor.</summary>
    public byte Position { get; set; }
}

/// <summary>A line of a movement. Table <c>StockMovementLines</c>; the id is created by the client.</summary>
public sealed class StockMovementLine
{
    public Guid Id { get; set; }

    public Guid MovementId { get; set; }

    /// <summary>0-based order in the editor.</summary>
    public short Position { get; set; }

    /// <summary>Becomes <c>NULL</c> when the article is deleted (<c>ON DELETE SET NULL</c>).</summary>
    public Guid? ArticleId { get; set; }

    /// <summary>Snapshot of the article name at the last save; shown for deleted articles.</summary>
    public string ArticleName { get; set; } = "";

    public Guid? LocationId { get; set; }

    public decimal? Quantity { get; set; }

    public EnteredAs? EnteredAs { get; set; }

    public decimal? BaseStock { get; set; }

    public List<StockMovementLineCount> Counts { get; set; } = [];
}

/// <summary>A delivery line's count at one destination location. Table <c>StockMovementLineCounts</c>.</summary>
public sealed class StockMovementLineCount
{
    public Guid LineId { get; set; }

    public Guid LocationId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>
/// The stock of one article at one location: the sum of its ledger rows (indexed view <c>ArticleLocationStock</c>, kept by SQL Server
/// on every ledger write). A pair whose rows cancel out is present with 0.
/// </summary>
public sealed class ArticleLocationStock
{
    public Guid ArticleId { get; set; }

    public Guid LocationId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>One row of the stock ledger, written when a movement is finalized. Table <c>StockEntries</c>.</summary>
public sealed class StockEntry
{
    public long Id { get; set; }

    public Guid MovementId { get; set; }

    public Guid ArticleId { get; set; }

    public Guid LocationId { get; set; }

    /// <summary>Never zero; the stock of a pair is the sum of its deltas.</summary>
    public decimal Delta { get; set; }

    /// <summary>The effective time of the ledger row: the movement's <c>EffectiveAt</c>. Stock at a moment is the sum of the rows effective before it (research R3).</summary>
    public DateTimeOffset EffectiveAt { get; set; }
}
