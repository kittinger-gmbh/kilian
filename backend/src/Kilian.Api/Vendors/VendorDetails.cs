using Kilian.Api.History;

namespace Kilian.Api.Vendors;

/// <summary>The <c>VendorDetails</c> schema: a <see cref="VendorResponse"/> plus created and last-changed stamps.</summary>
public sealed record VendorDetails(
    Guid Id,
    string Name,
    decimal CalculationFactor,
    bool IsActive,
    int ActiveArticleCount,
    string Etag,
    ChangeStamp Created,
    ChangeStamp LastChanged)
{
    public static VendorDetails From(VendorResponse vendor, ChangeStamp created, ChangeStamp lastChanged) =>
        new(vendor.Id, vendor.Name, vendor.CalculationFactor, vendor.IsActive, vendor.ActiveArticleCount, vendor.Etag, created, lastChanged);
}
