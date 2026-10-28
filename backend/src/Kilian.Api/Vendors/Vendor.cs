namespace Kilian.Api.Vendors;

/// <summary>A supplier (Lieferant). Table <c>Vendors</c>.</summary>
public sealed class Vendor
{
    public const int NameMaxLength = 100;

    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    /// <summary>1.00 to 9.99, at most two decimal places.</summary>
    public decimal CalculationFactor { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
