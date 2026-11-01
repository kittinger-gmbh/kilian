using Kilian.Api.History;

namespace Kilian.Api.StockLocations;

/// <summary>The <c>StockLocation</c> schema of the API contract (the entity is <see cref="StockLocation"/>); <see cref="Etag"/> is what <c>If-Match</c> expects.</summary>
public sealed record StockLocationResponse(Guid Id, string Name, bool IsActive, string Etag)
{
    public static StockLocationResponse From(StockLocation location) =>
        new(location.Id, location.Name, location.IsActive, Hosting.ETags.Format(location.RowVersion));
}

/// <summary>The <c>StockLocationDetails</c> schema: a <see cref="StockLocationResponse"/> plus created and last-changed stamps.</summary>
public sealed record StockLocationDetails(
    Guid Id,
    string Name,
    bool IsActive,
    string Etag,
    ChangeStamp Created,
    ChangeStamp LastChanged)
{
    public static StockLocationDetails From(StockLocationResponse location, ChangeStamp created, ChangeStamp lastChanged) =>
        new(location.Id, location.Name, location.IsActive, location.Etag, created, lastChanged);
}
