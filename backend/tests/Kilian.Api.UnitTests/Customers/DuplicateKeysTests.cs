using Kilian.Api.Customers;

namespace Kilian.Api.UnitTests.Customers;

// Duplicate warning keys (research R10, FR-008). The vectors are the binding examples of R10.
public sealed class DuplicateKeysTests
{
    [Theory]
    [InlineData("Hauptstraße", "5")]
    [InlineData("Hauptstrasse", "5")]
    [InlineData("Hauptstr.", "5")]
    [InlineData("HAUPTSTR.", "5")]
    [InlineData(" Haupt straße ", " 5 ")]
    public void AddressKey_StreetSpellingsOfHauptstrasse5_AreEqual(string street, string houseNumber)
    {
        var expected = DuplicateKeys.AddressKey("Hauptstraße", "5", "6020", "Innsbruck");
        Assert.NotNull(expected);
        Assert.Equal(expected, DuplicateKeys.AddressKey(street, houseNumber, "6020", "Innsbruck"));
    }

    [Fact]
    public void AddressKey_MariaTheresienStr_EqualsStrasseSpelling()
    {
        Assert.Equal(
            DuplicateKeys.AddressKey("Maria-Theresien-Str.", "3", "6020", "Innsbruck"),
            DuplicateKeys.AddressKey("Maria-Theresien-Straße", "3", "6020", "Innsbruck"));
    }

    [Fact]
    public void AddressKey_HouseNumberWithLetterAndSpace_IsEqual()
    {
        Assert.Equal(
            DuplicateKeys.AddressKey("Hauptstraße", "5a", "6020", "Innsbruck"),
            DuplicateKeys.AddressKey("Hauptstraße", "5 A", "6020", "Innsbruck"));
    }

    [Fact]
    public void AddressKey_DifferentHouseNumber_IsNotEqual() =>
        Assert.NotEqual(
            DuplicateKeys.AddressKey("Hauptstraße", "5", "6020", "Innsbruck"),
            DuplicateKeys.AddressKey("Hauptstraße", "50", "6020", "Innsbruck"));

    [Fact]
    public void AddressKey_DifferentStreet_IsNotEqual() =>
        Assert.NotEqual(
            DuplicateKeys.AddressKey("Hauptstraße", "5", "6020", "Innsbruck"),
            DuplicateKeys.AddressKey("Hauptgasse", "5", "6020", "Innsbruck"));

    [Fact]
    public void AddressKey_WithoutStreet_IsNull()
    {
        Assert.Null(DuplicateKeys.AddressKey("", "5", "6020", "Innsbruck"));
        Assert.Null(DuplicateKeys.AddressKey("   ", "", "6020", "Innsbruck"));
    }

    [Fact]
    public void AddressKey_PlaceWithSharpS_IsNotFolded()
    {
        Assert.NotEqual(
            DuplicateKeys.AddressKey("Hauptstraße", "5", "6020", "Groß"),
            DuplicateKeys.AddressKey("Hauptstraße", "5", "6020", "Gross"));
    }

    [Fact]
    public void NameKey_SharpSAndCaseFold_OnTheLastName()
    {
        var expected = DuplicateKeys.NameKey("Max", "Groß", "6020", "Innsbruck");
        Assert.Equal(expected, DuplicateKeys.NameKey("Max", "GROSS", "6020", "Innsbruck"));
        Assert.Equal(expected, DuplicateKeys.NameKey("max", "gross", "6020", "Innsbruck"));
    }

    [Fact]
    public void NameKey_CaseAndInnerSpaces_AreIgnored() =>
        Assert.Equal(
            DuplicateKeys.NameKey("Anna", "Muster", "6020", "Innsbruck"),
            DuplicateKeys.NameKey("ANNA ", "  MUSTER", "6020", "innsbruck"));

    [Fact]
    public void NameKey_DifferentPlz_IsNotEqual() =>
        Assert.NotEqual(
            DuplicateKeys.NameKey("Anna", "Muster", "6020", "Innsbruck"),
            DuplicateKeys.NameKey("Anna", "Muster", "6021", "Innsbruck"));
}
