using System.Text.Json;
using System.Text.RegularExpressions;
using Kilian.Api.Hosting;

namespace Kilian.Api.Customers;

/// <summary>
/// Request body of a customer create or update (feature 015, FR-005–FR-007, FR-036; data-model.md "Validation codes"). Validation returns
/// error codes, never prose. Text fields are trimmed; an empty optional text is <c>null</c>. The card number is part of the create body only
/// (<see cref="ValidateCreate"/>); an update never changes it (FR-015).
/// </summary>
/// <param name="DiscountLevelId">The raw <c>discountLevelId</c>; a value that is not a GUID is <c>notFound</c>.</param>
/// <param name="DiscountLevelGiven">True when the body contains <c>discountLevelId</c>, even as <c>null</c>: absent means the default level on create, <c>null</c> means none.</param>
public sealed record CustomerInput(
    string? FirstName,
    string? LastName,
    string? Street,
    string? HouseNumber,
    string? Plz,
    string? Place,
    string? Email,
    string? Phone,
    string? DiscountLevelId,
    bool DiscountLevelGiven = false,
    string? CardNumber = null)
{
    /// <summary>A German or Austrian PLZ: four digits, not beginning with 0.</summary>
    private static readonly Regex PlzPattern = new(@"^[1-9][0-9]{3}\z", RegexOptions.CultureInvariant);

    /// <summary>A pragmatic address check: one "@", no spaces, a dot in the domain part.</summary>
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+\z", RegexOptions.CultureInvariant);

    /// <summary>Digits, spaces and <c>+ / - ( )</c>.</summary>
    private static readonly Regex PhonePattern = new(@"^[0-9 +/()\-]+\z", RegexOptions.CultureInvariant);

    /// <summary>The chosen discount level, or <c>null</c> (none, or not a GUID; <see cref="Validate"/> reports the latter).</summary>
    public Guid? DiscountLevelGuid => Guid.TryParse(Normalised().DiscountLevelId, out var id) ? id : null;

    /// <summary>
    /// Reads the body leniently: a missing, <c>null</c> or non-string value counts as absent. <c>discountLevelId</c> is read as given, so
    /// that <see cref="DiscountLevelGiven"/> tells an explicit <c>null</c> from an absent property.
    /// </summary>
    public static CustomerInput From(JsonElement root) =>
        new(
            JsonBody.GetString(root, "firstName"),
            JsonBody.GetString(root, "lastName"),
            JsonBody.GetString(root, "street"),
            JsonBody.GetString(root, "houseNumber"),
            JsonBody.GetString(root, "plz"),
            JsonBody.GetString(root, "place"),
            JsonBody.GetString(root, "email"),
            JsonBody.GetString(root, "phone"),
            JsonBody.GetString(root, "discountLevelId"),
            root.TryGetProperty("discountLevelId", out _),
            JsonBody.GetString(root, "cardNumber"));

    /// <summary>The body with every text trimmed; blank optional texts become <c>null</c>. What is stored is always this form.</summary>
    public CustomerInput Normalised() =>
        this with
        {
            FirstName = Trim(FirstName),
            LastName = Trim(LastName),
            Street = Trim(Street),
            HouseNumber = Trim(HouseNumber),
            Plz = Trim(Plz),
            Place = Trim(Place),
            Email = Trim(Email),
            Phone = Trim(Phone),
            DiscountLevelId = Trim(DiscountLevelId),
            CardNumber = Trim(CardNumber),
        };

    /// <summary>
    /// The field errors of an update body (and the common part of a create): field name to one code. Empty when valid. The discount level
    /// is checked for its format only; that it exists is checked against the database by the endpoint (<c>notFound</c>).
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var input = Normalised();
        var errors = new Dictionary<string, string[]>();

        if (RequiredName(input.FirstName, Customer.NameMaxLength) is { } firstNameError)
        {
            errors["firstName"] = [firstNameError];
        }

        if (RequiredName(input.LastName, Customer.NameMaxLength) is { } lastNameError)
        {
            errors["lastName"] = [lastNameError];
        }

        if (MaxLength(input.Street, Customer.StreetMaxLength) is { } streetError)
        {
            errors["street"] = [streetError];
        }

        if (MaxLength(input.HouseNumber, Customer.HouseNumberMaxLength) is { } houseNumberError)
        {
            errors["houseNumber"] = [houseNumberError];
        }

        if (ValidatePlz(input.Plz) is { } plzError)
        {
            errors["plz"] = [plzError];
        }

        if (MaxLength(input.Place, Customer.PlaceMaxLength) is { } placeError)
        {
            errors["place"] = [placeError];
        }

        if (ValidateEmail(input.Email) is { } emailError)
        {
            errors["email"] = [emailError];
        }

        if (ValidatePhone(input.Phone) is { } phoneError)
        {
            errors["phone"] = [phoneError];
        }

        if (input.DiscountLevelId is not null && !Guid.TryParse(input.DiscountLevelId, out _))
        {
            errors["discountLevelId"] = ["notFound"];
        }

        return errors;
    }

    /// <summary>
    /// The errors of a create body: <see cref="Validate"/> plus the optional pre-printed card number (FR-013). Absent, <c>null</c> or blank
    /// means generate, which is valid. A duplicate of a card already issued (<c>cardNumberTaken</c>) is checked by the database, not here.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> ValidateCreate()
    {
        var errors = new Dictionary<string, string[]>(Validate());
        var card = Normalised().CardNumber;
        if (card is not null && CustomerCards.Validate(card) is { Error: { } cardError })
        {
            errors["cardNumber"] = [cardError];
        }

        return errors;
    }

    private static string? Trim(string? value) => value?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    private static string? RequiredName(string? value, int maxLength) =>
        value is null ? "required" : MaxLength(value, maxLength);

    private static string? MaxLength(string? value, int maxLength) =>
        value is not null && value.Length > maxLength ? "tooLong" : null;

    private static string? ValidatePlz(string? plz) =>
        plz is null || PlzPattern.IsMatch(plz) ? null : "invalidFormat";

    private static string? ValidateEmail(string? email)
    {
        if (email is null)
        {
            return null;
        }

        if (email.Length > Customer.EmailMaxLength)
        {
            return "tooLong";
        }

        return EmailPattern.IsMatch(email) ? null : "invalidFormat";
    }

    private static string? ValidatePhone(string? phone)
    {
        if (phone is null)
        {
            return null;
        }

        if (phone.Length > Customer.PhoneMaxLength)
        {
            return "tooLong";
        }

        return PhonePattern.IsMatch(phone) ? null : "invalidCharacters";
    }
}
