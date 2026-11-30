namespace Kilian.Api.Inventory;

/// <summary>An inventory count (Inventur) of one location for one Stichtag. Table <c>InventoryRuns</c> (data-model.md).</summary>
public sealed class InventoryRun
{
    public const int CreatedByIdMaxLength = 64;
    public const int CreatedByNameMaxLength = 256;

    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid LocationId { get; set; }

    /// <summary>The Stichtag: the counted stock is the stock at the end of this day in the shop's time zone.</summary>
    public DateOnly InventoryDate { get; set; }

    /// <summary>Derived from <see cref="InventoryDate"/> by <c>ShopClock.CutoffFor</c>: the first instant after the Stichtag, as UTC.</summary>
    public DateTimeOffset CutoffAt { get; set; }

    public InventoryStatus Status { get; set; } = InventoryStatus.Open;

    /// <summary>Set on booking: the correction that books the differences.</summary>
    public Guid? MovementId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedById { get; set; } = "";

    public string CreatedByName { get; set; } = "";

    public DateTimeOffset LastChangedAt { get; set; }

    public string LastChangedById { get; set; } = "";

    public string LastChangedByName { get; set; } = "";

    public DateTimeOffset? BookedAt { get; set; }

    public string? BookedByName { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>The state of a run. Stored as <c>tinyint</c>; append only, never renumber.</summary>
public enum InventoryStatus : byte
{
    Open = 1,
    Closed = 2,
    Booked = 3,
}
