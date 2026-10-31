namespace Kilian.Api.Vendors;

/// <summary>The <c>VendorRef</c> schema: a vendor as shown inside another item.</summary>
public sealed record VendorRef(Guid Id, string Name, bool IsActive)
{
    public static VendorRef From(Vendor vendor) => new(vendor.Id, vendor.Name, vendor.IsActive);
}

/// <summary>The <c>Vendor</c> schema of the API contract; <see cref="Etag"/> is what <c>If-Match</c> expects for actions from the list.</summary>
public sealed record VendorResponse(Guid Id, string Name, decimal CalculationFactor, bool IsActive, string Etag)
{
    public static VendorResponse From(Vendor vendor) =>
        new(vendor.Id, vendor.Name, vendor.CalculationFactor, vendor.IsActive, Hosting.ETags.Format(vendor.RowVersion));
}
