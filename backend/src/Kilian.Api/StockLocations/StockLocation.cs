namespace Kilian.Api.StockLocations;

/// <summary>A place where stock is kept (Lagerort). Table <c>StockLocations</c>.</summary>
public sealed class StockLocation
{
    public const int NameMaxLength = 100;

    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
