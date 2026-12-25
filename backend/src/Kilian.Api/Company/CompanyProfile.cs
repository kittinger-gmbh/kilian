namespace Kilian.Api.Company;

/// <summary>The single company profile row (<c>Id = 1</c>, table <c>CompanyProfile</c>); the current data is also kept as a <see cref="CompanyProfileVersion"/>.</summary>
public sealed class CompanyProfile
{
    public const byte SingleId = 1;

    public byte Id { get; set; } = SingleId;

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

    /// <summary>Binary PBM (<c>P4</c>), width at most 576, height at most 200.</summary>
    public byte[]? LogoPbm { get; set; }

    public short? LogoWidth { get; set; }

    public short? LogoHeight { get; set; }

    public Guid CurrentVersionId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
