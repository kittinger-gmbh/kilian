using System.Text.Json;
using Kilian.Api.Customers;

namespace Kilian.Api.UnitTests.Customers;

// Validation of the customer body (feature 015, FR-005–FR-007, FR-013, data-model.md "Validation codes").
public sealed class CustomerInputTests
{
    private static CustomerInput Create(string json)
    {
        using var document = JsonDocument.Parse(json);
        return CustomerInput.From(document.RootElement);
    }

    private static CustomerInput Valid(
        string? firstName = "Anna",
        string? lastName = "Muster",
        string? plz = "6020",
        string? email = null,
        string? phone = null,
        string? card = null) =>
        new(firstName, lastName, null, null, plz, null, email, phone, null, false, card);

    [Fact]
    public void Validate_ValidBody_HasNoErrors()
    {
        Assert.Empty(Valid().Validate());
        Assert.Empty(Valid(plz: null).Validate());
    }

    [Fact]
    public void Validate_NameRequiredAndMaxLength()
    {
        Assert.Equal(["required"], Valid(firstName: null).Validate()["firstName"]);
        Assert.Equal(["required"], Valid(lastName: "   ").Validate()["lastName"]);
        Assert.Empty(Valid(firstName: new string('a', 100)).Validate());
        Assert.Equal(["tooLong"], Valid(firstName: new string('a', 101)).Validate()["firstName"]);
        Assert.Equal(["tooLong"], Valid(lastName: new string('a', 101)).Validate()["lastName"]);
    }

    [Fact]
    public void Validate_TextsAreTrimmed_BeforeTheLengthCheck()
    {
        var input = Valid(firstName: "  " + new string('a', 100) + "  ");

        Assert.Empty(input.Validate());
        Assert.Equal(new string('a', 100), input.Normalised().FirstName);
    }

    [Fact]
    public void Validate_OptionalAddressTextsHaveMaxLengths()
    {
        var input = new CustomerInput("Anna", "Muster", new string('s', 151), new string('h', 31), null, new string('o', 101), null, null, null);

        var errors = input.Validate();

        Assert.Equal(["tooLong"], errors["street"]);
        Assert.Equal(["tooLong"], errors["houseNumber"]);
        Assert.Equal(["tooLong"], errors["place"]);
    }

    [Theory]
    [InlineData("602")]
    [InlineData("0123")]
    [InlineData("12345")]
    [InlineData("60a0")]
    public void Validate_PlzMustBeFourDigitsNotStartingWithZero(string plz) =>
        Assert.Equal(["invalidFormat"], Valid(plz: plz).Validate()["plz"]);

    [Fact]
    public void Validate_PlzTrimmedAndAbsentAreValid()
    {
        Assert.Empty(Valid(plz: " 1010 ").Validate());
        Assert.Empty(Valid(plz: "   ").Validate());
    }

    [Theory]
    [InlineData("anna@")]
    [InlineData("anna muster@example.test")]
    [InlineData("anna@example")]
    public void Validate_EmailFormat(string email) =>
        Assert.Equal(["invalidFormat"], Valid(email: email).Validate()["email"]);

    [Fact]
    public void Validate_EmailLengthIsCheckedBeforeFormat()
    {
        var local = new string('a', 250);

        Assert.Equal(["tooLong"], Valid(email: local + "@x.at").Validate()["email"]);
        Assert.Empty(Valid(email: "anna.muster@example.test").Validate());
    }

    [Theory]
    [InlineData("+43 512 000000")]
    [InlineData("(0512) 00-00/00")]
    public void Validate_PhoneAcceptsDigitsSpacesAndSeparators(string phone) =>
        Assert.Empty(Valid(phone: phone).Validate());

    [Fact]
    public void Validate_PhoneCharactersAndLength()
    {
        Assert.Equal(["invalidCharacters"], Valid(phone: "+43 abc").Validate()["phone"]);
        Assert.Equal(["tooLong"], Valid(phone: new string('1', 41)).Validate()["phone"]);
    }

    [Fact]
    public void Validate_DiscountLevelIdThatIsNoGuid_IsNotFound()
    {
        var input = new CustomerInput("Anna", "Muster", null, null, null, null, null, null, "not-a-guid", true);

        Assert.Equal(["notFound"], input.Validate()["discountLevelId"]);
        Assert.Null(input.DiscountLevelGuid);
    }

    [Fact]
    public void From_ReadsDiscountLevelGivenEvenWhenNull()
    {
        var absent = Create("{\"firstName\":\"Anna\",\"lastName\":\"Muster\"}");
        var explicitNull = Create("{\"firstName\":\"Anna\",\"lastName\":\"Muster\",\"discountLevelId\":null}");
        var given = Create("{\"firstName\":\"Anna\",\"lastName\":\"Muster\",\"discountLevelId\":\"7d3f7a52-6f5c-4f1b-9d55-6b1f0f0c1a11\"}");

        Assert.False(absent.DiscountLevelGiven);
        Assert.True(explicitNull.DiscountLevelGiven);
        Assert.Null(explicitNull.DiscountLevelGuid);
        Assert.True(given.DiscountLevelGiven);
        Assert.Equal(Guid.Parse("7d3f7a52-6f5c-4f1b-9d55-6b1f0f0c1a11"), given.DiscountLevelGuid);
    }

    [Fact]
    public void From_WrongJsonTypesCountAsAbsent()
    {
        var input = Create("{\"firstName\":42,\"lastName\":true,\"plz\":[]}");

        Assert.Null(input.FirstName);
        Assert.Null(input.LastName);
        Assert.Null(input.Plz);
        Assert.Equal(["required"], input.Validate()["firstName"]);
    }

    [Fact]
    public void ValidateCreate_AbsentOrBlankCardNumber_MeansGenerate()
    {
        Assert.Empty(Valid(card: null).ValidateCreate());
        Assert.Empty(Valid(card: "   ").ValidateCreate());
    }

    [Fact]
    public void ValidateCreate_SuppliedCardNumberUsesTheCardCodes()
    {
        var valid = CardWithCheckDigit("2147391", "02471");
        var wrongCheck = valid[..12] + (valid[12] == '0' ? '1' : '0');

        Assert.Empty(Valid(card: "2147-391 " + valid[7..]).ValidateCreate());
        Assert.Equal(["invalidFormat"], Valid(card: "21473910247").ValidateCreate()["cardNumber"]);
        Assert.Equal(["invalidCheckDigit"], Valid(card: wrongCheck).ValidateCreate()["cardNumber"]);
        Assert.Equal(["outsideCustomerRange"], Valid(card: CardWithCheckDigit("2100000", "00001")).ValidateCreate()["cardNumber"]);
    }

    [Fact]
    public void Validate_IgnoresTheCardNumber_ForUpdates()
    {
        // An update never changes the card (FR-015); its body is validated without the card rules.
        Assert.Empty(Valid(card: "garbage").Validate());
    }

    /// <summary>A 13-digit EAN with the given prefix and body and its GS1 check digit (computed here, not with the production code).</summary>
    private static string CardWithCheckDigit(string prefix, string body)
    {
        var digits = prefix + body;
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            sum += (digits[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        }

        return digits + ((10 - sum % 10) % 10);
    }
}
