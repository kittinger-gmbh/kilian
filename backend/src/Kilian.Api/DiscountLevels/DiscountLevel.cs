namespace Kilian.Api.DiscountLevels;

/// <summary>
/// A discount level (Rabattstufe) such as "Stammkunde 5 %" (feature 015). Table <c>DiscountLevels</c>. At most one level is the default
/// (filtered unique index on <see cref="IsDefault"/>).
/// </summary>
public sealed class DiscountLevel
{
    public const int NameMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Trimmed, 1 to 100 characters; unique case-insensitively.</summary>
    public string Name { get; set; } = "";

    /// <summary>Between 0 and 100, two decimals.</summary>
    public decimal Percent { get; set; }

    public bool IsDefault { get; set; }

    /// <summary>SQL Server <c>rowversion</c>; concurrency token and source of the ETag.</summary>
    public byte[] RowVersion { get; set; } = [];
}
