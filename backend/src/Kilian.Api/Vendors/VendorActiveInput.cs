namespace Kilian.Api.Vendors;

/// <summary>Request body for deactivating or reactivating a vendor. Nullable so that a missing value yields the code <c>required</c>.</summary>
public sealed record VendorActiveInput(bool? IsActive);
