namespace Kilian.Api.TaxRates;

/// <summary>A tax rate (Steuersatz). Table <c>TaxRates</c>. The percentage never changes.</summary>
public sealed class TaxRate
{
    /// <summary>Assigned by the server with <see cref="Guid.CreateVersion7()"/>; never changes, never reused.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>0 to 100 inclusive, at most two decimal places; unique among all tax rates.</summary>
    public decimal Percentage { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
