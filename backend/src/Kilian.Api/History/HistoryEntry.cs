namespace Kilian.Api.History;

/// <summary>The kind of item an entry is about. Stored as <c>tinyint</c>; append only, never renumber.</summary>
public enum HistoryEntityType : byte
{
    Vendor = 0,
    TaxRate = 1,
    ProceedsAccount = 2,
    Category = 3,
    Article = 4,
    StockLocation = 5,
    MovementReason = 6,
    StockMovement = 7,
    InventoryRun = 8,
    Register = 9,
    Printer = 10,
    CardTerminal = 11,
    Customer = 12,
    DiscountLevel = 13,
    CompanyProfile = 14,
}

/// <summary>The <c>HistoryEvent</c> schema.</summary>
public enum HistoryEvent : byte
{
    Created,
    Changed,
    Deactivated,
    Reactivated,
    Deleted,
    Finalized,
    Closed = 6,
    Reopened = 7,
    Booked = 8,
    MenuLockActivated = 9,
    MenuLockFailed = 10,
    PinViewed = 11,
    PinRenewed = 12,
    Anonymised = 13,
    CardReplaced = 14,
}

/// <summary>
/// Append-only audit entry, shared by every kind. Table <c>HistoryEntries</c>; <see cref="EntityId"/> has no foreign key,
/// so entries outlive the item.
/// </summary>
public sealed class HistoryEntry
{
    public const int ActorIdMaxLength = 64;
    public const int ActorNameMaxLength = 256;
    public const int CausedByNameMaxLength = 203;

    public long Id { get; set; }

    public HistoryEntityType EntityType { get; set; }

    public Guid EntityId { get; set; }

    public HistoryEvent Event { get; set; }

    /// <summary>UTC, from the injected <see cref="TimeProvider"/>; the same value for all entries of one action.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Entra <c>oid</c> of the person who acted. Personal data, never exposed.</summary>
    public string ActorId { get; set; } = "";

    /// <summary>Display name of the person who acted at that time. Personal data, Admins only.</summary>
    public string ActorName { get; set; } = "";

    /// <summary>Set on cascaded category status changes: the category the Admin acted on.</summary>
    public Guid? CausedById { get; set; }

    /// <summary>Display name of that category at that time.</summary>
    public string? CausedByName { get; set; }

    /// <summary>JSON array <c>[{field, old, new}]</c> keeping JSON value types.</summary>
    public string Changes { get; set; } = "[]";
}
