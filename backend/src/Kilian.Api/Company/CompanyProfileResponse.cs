using Kilian.Api.History;

namespace Kilian.Api.Company;

/// <summary>The company profile as returned by <c>GET</c> and <c>PUT /api/company-profile</c> (contract schema <c>CompanyProfile</c>).</summary>
/// <param name="Complete">Name, street, postal code and town are set (needed for a start receipt).</param>
/// <param name="Logo">Base64 of the binary PBM, <c>null</c> without a logo.</param>
/// <param name="LastChanged">The newest version's time and author; <c>null</c> before the first save.</param>
public sealed record CompanyProfileResponse(
    string Name,
    string Street,
    string PostalCode,
    string Town,
    string Country,
    string? VatId,
    string? Phone,
    string? Email,
    string? Website,
    string? HeaderText,
    string? FooterText,
    string? Logo,
    short? LogoWidth,
    short? LogoHeight,
    bool Complete,
    ChangeStamp? LastChanged)
{
    /// <summary>All fields empty, as served before the first save.</summary>
    public static CompanyProfileResponse Empty { get; } = new(
        "", "", "", "", CompanyProfileValidator.Austria, null, null, null, null, null, null, null, null, null, false, null);

    public static CompanyProfileResponse From(CompanyProfile profile, ChangeStamp? lastChanged) => new(
        profile.Name,
        profile.Street,
        profile.PostalCode,
        profile.Town,
        profile.Country,
        profile.VatId,
        profile.Phone,
        profile.Email,
        profile.Website,
        profile.HeaderText,
        profile.FooterText,
        profile.LogoPbm is null ? null : Convert.ToBase64String(profile.LogoPbm),
        profile.LogoWidth,
        profile.LogoHeight,
        profile.Name.Length > 0 && profile.Street.Length > 0 && profile.PostalCode.Length > 0 && profile.Town.Length > 0,
        lastChanged);
}
