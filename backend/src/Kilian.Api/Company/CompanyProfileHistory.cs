using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Company;

/// <summary>Builds the <see cref="HistoryEntry.Changes"/> payload of the company profile, from the shared <see cref="HistoryChange"/> helper.</summary>
public static class CompanyProfileHistory
{
    /// <summary>The history entity id of the single profile (history entries are keyed by a <see cref="Guid"/>).</summary>
    public static readonly Guid EntityId = new(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public static IReadOnlyList<HistoryChange> Created(CompanyProfile profile) =>
        HistoryChange.Created(Snapshot(profile).Where(a => a.Value is not null).ToList());

    /// <summary>Only the fields that differ; empty when the save changed nothing.</summary>
    public static IReadOnlyList<HistoryChange> Changed(CompanyProfile before, CompanyProfile after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after));

    /// <summary>A copy of the data columns, taken before a save changes the tracked row.</summary>
    public static CompanyProfile Of(CompanyProfile profile) => new()
    {
        Name = profile.Name,
        Street = profile.Street,
        PostalCode = profile.PostalCode,
        Town = profile.Town,
        Country = profile.Country,
        VatId = profile.VatId,
        Phone = profile.Phone,
        Email = profile.Email,
        Website = profile.Website,
        HeaderText = profile.HeaderText,
        FooterText = profile.FooterText,
        LogoPbm = profile.LogoPbm,
        LogoWidth = profile.LogoWidth,
        LogoHeight = profile.LogoHeight,
    };

    /// <summary>Tracked attributes in display order. The logo is listed by its size (<c>"576 x 200"</c>), not by its bytes.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(CompanyProfile profile) =>
    [
        ("name", JsonValue.Create(profile.Name)),
        ("street", JsonValue.Create(profile.Street)),
        ("postalCode", JsonValue.Create(profile.PostalCode)),
        ("town", JsonValue.Create(profile.Town)),
        ("country", JsonValue.Create(profile.Country)),
        ("vatId", JsonValue.Create(profile.VatId)),
        ("phone", JsonValue.Create(profile.Phone)),
        ("email", JsonValue.Create(profile.Email)),
        ("website", JsonValue.Create(profile.Website)),
        ("headerText", JsonValue.Create(profile.HeaderText)),
        ("footerText", JsonValue.Create(profile.FooterText)),
        ("logo", profile.LogoWidth is { } w && profile.LogoHeight is { } h ? JsonValue.Create($"{w} x {h}") : null),
    ];
}
