using Kilian.Api.History;

namespace Kilian.Api.DiscountLevels;

/// <summary>
/// The <c>DiscountLevel</c> schema of the API contract: the level, the number of customers that use it (any status) and the created and
/// last-changed stamps. <see cref="ChangeStamp.By"/> is only set for callers holding <c>discountLevels.manage</c>. The ETag is the
/// <c>ETag</c> header, not a body property.
/// </summary>
public sealed record DiscountLevelResponse(
    Guid Id,
    string Name,
    decimal Percent,
    bool IsDefault,
    int CustomerCount,
    ChangeStamp Created,
    ChangeStamp Changed)
{
    public static DiscountLevelResponse From(DiscountLevel level, int customerCount, ChangeStamp created, ChangeStamp changed) =>
        new(level.Id, level.Name, level.Percent, level.IsDefault, customerCount, created, changed);
}
