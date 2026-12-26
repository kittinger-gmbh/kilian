using System.Text.Json;
using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.UnitTests.ProceedsAccounts;

/// <summary>
/// Research R2 and data-model "Changed: ProceedsAccounts": the kind is derived from the number (2000 to 2999 asset, 3000 to 3999
/// clearing (feature 017), 4000 to 4999 proceeds), other numbers are refused, and the tax rate is required for proceeds accounts and forbidden for asset accounts.
/// Written before the asset rules exist (T034): the asset cases fail on their assertions.
/// </summary>
public sealed class AccountKindTests
{
    private static ProceedsAccountInput Create(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ProceedsAccountInput.From(document.RootElement);
    }

    private static string Body(string accountNumber, bool withTaxRate) =>
        withTaxRate
            ? $"{{\"accountNumber\":{accountNumber},\"name\":\"Konto\",\"taxRateId\":\"{Guid.NewGuid()}\"}}"
            : $"{{\"accountNumber\":{accountNumber},\"name\":\"Konto\"}}";

    [Theory]
    [InlineData((short)2000, AccountKind.Asset)]
    [InlineData((short)2999, AccountKind.Asset)]
    [InlineData((short)3000, AccountKind.Clearing)]
    [InlineData((short)3999, AccountKind.Clearing)]
    [InlineData((short)4000, AccountKind.Proceeds)]
    [InlineData((short)4999, AccountKind.Proceeds)]
    public void Kind_IsDerivedFromTheNumber(short number, AccountKind expected)
    {
        var account = new ProceedsAccount { AccountNumber = number };

        Assert.Equal(expected, account.Kind);
    }

    [Theory]
    [InlineData("1999")]
    [InlineData("5000")]
    public void NumbersOutsideBothRanges_AreRefusedWithOutOfRange(string accountNumber)
    {
        var errors = Create(Body(accountNumber, withTaxRate: true)).Validate();

        Assert.True(errors.ContainsKey("accountNumber"));
        Assert.Equal(["outOfRange"], errors["accountNumber"]);
    }

    [Fact]
    public void AssetNumber_WithoutTaxRate_IsValid()
    {
        var errors = Create(Body("2700", withTaxRate: false)).Validate();

        Assert.Empty(errors);
    }

    [Fact]
    public void AssetNumber_WithTaxRate_IsNotAllowed()
    {
        var errors = Create(Body("2700", withTaxRate: true)).Validate();

        Assert.True(errors.ContainsKey("taxRateId"));
        Assert.Equal(["notAllowed"], errors["taxRateId"]);
    }

    [Theory]
    [InlineData("3000")]
    [InlineData("3999")]
    public void ClearingNumber_IsValidWithoutTaxRate_AndRefusesOne(string number)
    {
        Assert.Empty(Create(Body(number, withTaxRate: false)).Validate());
        Assert.Equal(["notAllowed"], Create(Body(number, withTaxRate: true)).Validate()["taxRateId"]);
    }

    [Fact]
    public void ProceedsNumber_WithoutTaxRate_IsRequired()
    {
        var errors = Create(Body("4020", withTaxRate: false)).Validate();

        Assert.True(errors.ContainsKey("taxRateId"));
        Assert.Equal(["required"], errors["taxRateId"]);
    }

    [Fact]
    public void ProceedsNumber_WithTaxRate_IsValid()
    {
        var errors = Create(Body("4020", withTaxRate: true)).Validate();

        Assert.Empty(errors);
    }
}
