namespace Kilian.Api.Company;

/// <summary>One saved state of the company profile (table <c>CompanyProfileVersions</c>); inserted on every save, never updated or deleted.</summary>
public sealed class CompanyProfileVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = "";

    public string Street { get; set; } = "";

    public string PostalCode { get; set; } = "";

    public string Town { get; set; } = "";

    public string Country { get; set; } = "Österreich";

    public string? VatId { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Website { get; set; }

    public string? HeaderText { get; set; }

    public string? FooterText { get; set; }

    public byte[]? LogoPbm { get; set; }

    public short? LogoWidth { get; set; }

    public short? LogoHeight { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid CreatedById { get; set; }

    public string CreatedByName { get; set; } = "";
}
