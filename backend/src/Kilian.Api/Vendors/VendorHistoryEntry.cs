namespace Kilian.Api.Vendors;

public enum VendorEvent : byte
{
    Created,
    Changed,
    Deactivated,
    Reactivated,
    Deleted,
}

/// <summary>
/// Append-only audit entry. Table <c>VendorHistoryEntries</c>; <see cref="VendorId"/> has no foreign key,
/// so entries outlive the vendor.
/// </summary>
public sealed class VendorHistoryEntry
{
    public const int ActorIdMaxLength = 64;
    public const int ActorNameMaxLength = 256;

    public long Id { get; set; }

    public Guid VendorId { get; set; }

    public VendorEvent Event { get; set; }

    /// <summary>UTC, from the injected <see cref="TimeProvider"/>.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Entra <c>oid</c> of the acting Admin. Personal data, never exposed.</summary>
    public string ActorId { get; set; } = "";

    /// <summary>Display name of the acting Admin at that time. Personal data, Admins only.</summary>
    public string ActorName { get; set; } = "";

    /// <summary>JSON array <c>[{field, old, new}]</c> keeping JSON value types.</summary>
    public string Changes { get; set; } = "[]";
}
