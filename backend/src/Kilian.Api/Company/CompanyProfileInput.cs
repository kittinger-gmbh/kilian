using System.Text.Json;
using System.Text.RegularExpressions;
using Kilian.Api.Hosting;

namespace Kilian.Api.Company;

/// <summary>
/// Request body of <c>PUT /api/company-profile</c> and <c>POST /api/company-profile/receipt-preview</c> (data-model "CompanyProfile").
/// <c>logo</c> is a base64 binary PBM: omitted keeps the saved logo, <c>null</c> removes it.
/// </summary>
public sealed record CompanyProfileInput
{
    public string? Name { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? Town { get; init; }

    public string? Country { get; init; }

    public string? VatId { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? Website { get; init; }

    public string? HeaderText { get; init; }

    public string? FooterText { get; init; }

    /// <summary>Base64 of a binary PBM (<c>P4</c>), width at most 576, height at most 200; <c>null</c> removes the logo, omitted keeps it.</summary>
    public string? Logo { get; init; }
}

/// <summary>What <see cref="CompanyProfileValidator.Validate"/> accepted: normalised values, and how to treat the logo.</summary>
/// <param name="Name">Trimmed name with <c>\n</c> line breaks, at most 2 lines.</param>
/// <param name="Street">Trimmed street.</param>
/// <param name="PostalCode">Trimmed postal code.</param>
/// <param name="Town">Trimmed town.</param>
/// <param name="Country">Trimmed country.</param>
/// <param name="VatId">VAT ID or <c>null</c>.</param>
/// <param name="Phone">Phone or <c>null</c>.</param>
/// <param name="Email">E-mail or <c>null</c>.</param>
/// <param name="Website">Website or <c>null</c>.</param>
/// <param name="HeaderText">Header text with <c>\n</c> line breaks, or <c>null</c>.</param>
/// <param name="FooterText">Footer text with <c>\n</c> line breaks, or <c>null</c>.</param>
/// <param name="LogoSent"><c>true</c> when the body contained <c>logo</c> (a new logo, or <c>null</c> to remove it).</param>
/// <param name="LogoPbm">The raw PBM bytes of the new logo; <c>null</c> when none was sent or the logo is to be removed.</param>
/// <param name="Logo">The decoded new logo; <c>null</c> when none was sent or the logo is to be removed.</param>
public sealed record ValidCompanyProfile(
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
    bool LogoSent,
    byte[]? LogoPbm,
    PbmImage? Logo);

/// <summary>Reads and validates the company profile body. Errors are codes per field, at most one code per field.</summary>
public static partial class CompanyProfileValidator
{
    public const string Required = "required";
    public const string TooLong = "tooLong";
    public const string InvalidFormat = "invalidFormat";
    public const string TooManyLines = "tooManyLines";

    public const int NameMaxLength = 100;
    public const int NameMaxLines = 2;
    public const int PostalCodeMaxLength = 10;
    public const int CountryMaxLength = 60;
    public const int VatIdMaxLength = 20;
    public const int ContactMaxLength = 100;
    public const int TextMaxLength = 200;
    public const int TextMaxLines = 4;

    public const string Austria = "Österreich";

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex AustrianPostalCode();

    [GeneratedRegex(@"^ATU\d{8}$")]
    private static partial Regex AustrianVatId();

    [GeneratedRegex(@"^[A-Z]{2}[0-9A-Z+*.]{2,12}$")]
    private static partial Regex ForeignVatId();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailAddress();

    /// <summary>Reads the body leniently: a property of the wrong JSON type counts as absent. <c>null</c> when the body is not a JSON object.</summary>
    public static async Task<(CompanyProfileInput Input, bool LogoSent)?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return null;
        }

        var logoSent = root.EnumerateObject().Any(p => p.NameEquals("logo") && p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Null);
        var input = new CompanyProfileInput
        {
            Name = JsonBody.GetString(root, "name"),
            Street = JsonBody.GetString(root, "street"),
            PostalCode = JsonBody.GetString(root, "postalCode"),
            Town = JsonBody.GetString(root, "town"),
            Country = JsonBody.GetString(root, "country"),
            VatId = JsonBody.GetString(root, "vatId"),
            Phone = JsonBody.GetString(root, "phone"),
            Email = JsonBody.GetString(root, "email"),
            Website = JsonBody.GetString(root, "website"),
            HeaderText = JsonBody.GetString(root, "headerText"),
            FooterText = JsonBody.GetString(root, "footerText"),
            Logo = JsonBody.GetString(root, "logo"),
        };
        return (input, logoSent);
    }

    /// <summary>Validates the input; <paramref name="errors"/> is empty and the result set when valid.</summary>
    public static ValidCompanyProfile? Validate(CompanyProfileInput input, bool logoSent, out IReadOnlyDictionary<string, string[]> errors)
    {
        var found = new Dictionary<string, string[]>();
        errors = found;

        var name = RequiredText(input.Name is null ? null : NormalizeLineBreaks(input.Name), NameMaxLength, "name", found);
        if (name is not null && name.Split('\n').Length > NameMaxLines)
        {
            found["name"] = [TooManyLines];
        }

        var street = RequiredText(input.Street, NameMaxLength, "street", found);
        var town = RequiredText(input.Town, NameMaxLength, "town", found);
        var country = RequiredText(input.Country, CountryMaxLength, "country", found);
        var austria = string.Equals(country, Austria, StringComparison.OrdinalIgnoreCase);

        var postalCode = input.PostalCode?.Trim() ?? "";
        if (postalCode.Length == 0)
        {
            found["postalCode"] = [Required];
        }
        else if (austria ? !AustrianPostalCode().IsMatch(postalCode) : postalCode.Length > PostalCodeMaxLength)
        {
            found["postalCode"] = [austria ? InvalidFormat : TooLong];
        }

        var vatId = Optional(input.VatId);
        if (vatId is not null && !(vatId.Length <= VatIdMaxLength && (austria ? AustrianVatId() : ForeignVatId()).IsMatch(vatId)))
        {
            found["vatId"] = [InvalidFormat];
        }

        var phone = OptionalLimited(input.Phone, ContactMaxLength, "phone", found);
        var website = OptionalLimited(input.Website, ContactMaxLength, "website", found);
        var email = OptionalLimited(input.Email, ContactMaxLength, "email", found);
        if (email is not null && !found.ContainsKey("email") && !EmailAddress().IsMatch(email))
        {
            found["email"] = [InvalidFormat];
        }

        var header = Text(input.HeaderText, "headerText", found);
        var footer = Text(input.FooterText, "footerText", found);

        byte[]? logoBytes = null;
        PbmImage? logo = null;
        if (logoSent && input.Logo is not null)
        {
            if (!TryDecode(input.Logo, out logoBytes))
            {
                found["logo"] = [Pbm.InvalidPbm];
            }
            else if (!Pbm.TryParse(logoBytes, out logo, out var logoError))
            {
                found["logo"] = [logoError!];
            }
        }

        return found.Count > 0
            ? null
            : new ValidCompanyProfile(name!, street!, postalCode, town!, country!, vatId, phone, email, website, header, footer, logoSent, logoBytes, logo);
    }

    private static string? RequiredText(string? value, int maxLength, string field, Dictionary<string, string[]> errors)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            errors[field] = [Required];
            return null;
        }

        if (trimmed.Length > maxLength)
        {
            errors[field] = [TooLong];
            return null;
        }

        return trimmed;
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? OptionalLimited(string? value, int maxLength, string field, Dictionary<string, string[]> errors)
    {
        var trimmed = Optional(value);
        if (trimmed is not null && trimmed.Length > maxLength)
        {
            errors[field] = [TooLong];
        }

        return trimmed;
    }

    /// <summary>Header or footer text: line breaks are normalised to <c>\n</c>; at most 200 characters and 4 lines.</summary>
    private static string? Text(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = NormalizeLineBreaks(value).Trim('\n', ' ');
        if (text.Length > TextMaxLength)
        {
            errors[field] = [TooLong];
        }
        else if (text.Split('\n').Length > TextMaxLines)
        {
            errors[field] = [TooManyLines];
        }

        return text;
    }

    private static string NormalizeLineBreaks(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static bool TryDecode(string base64, out byte[] bytes)
    {
        // The request size limit keeps the string short; the decoded size is checked against the PBM limits afterwards.
        var buffer = new byte[(base64.Length * 3 / 4) + 3];
        if (Convert.TryFromBase64String(base64, buffer, out var written))
        {
            bytes = buffer[..written];
            return true;
        }

        bytes = [];
        return false;
    }
}
