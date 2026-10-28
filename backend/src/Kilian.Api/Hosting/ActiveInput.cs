namespace Kilian.Api.Hosting;

/// <summary>
/// The <c>ActiveInput</c> schema: request body for deactivating or reactivating a tax rate, proceeds account or category.
/// Nullable so that a missing value yields the code <c>required</c>.
/// </summary>
public sealed record ActiveInput(bool? IsActive);
