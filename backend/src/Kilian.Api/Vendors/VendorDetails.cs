using System.Text.Json.Serialization;

namespace Kilian.Api.Vendors;

/// <summary>When, and for Admins by whom, something happened. <see cref="By"/> is omitted for callers without <c>vendors.manage</c>.</summary>
public sealed record ChangeStamp(DateTimeOffset At, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? By);

/// <summary>The <c>VendorDetails</c> schema: a <see cref="VendorResponse"/> plus created and last-changed stamps.</summary>
public sealed record VendorDetails(
    Guid Id,
    string Name,
    decimal CalculationFactor,
    bool IsActive,
    string Etag,
    ChangeStamp Created,
    ChangeStamp LastChanged)
{
    public static VendorDetails From(VendorResponse vendor, ChangeStamp created, ChangeStamp lastChanged) =>
        new(vendor.Id, vendor.Name, vendor.CalculationFactor, vendor.IsActive, vendor.Etag, created, lastChanged);
}

/// <summary>The <c>VendorHistoryEntry</c> schema. Deliberately has no actor id.</summary>
public sealed record VendorHistoryEntryResponse(
    long Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] VendorEvent Event,
    DateTimeOffset OccurredAt,
    string By,
    IReadOnlyList<VendorChange> Changes);
