using System.Text.Json;
using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.UnitTests.ProceedsAccounts;

// Assumed API (implemented by T053):
//   public sealed record ProceedsAccountInput(decimal? AccountNumber, string? Name, Guid? TaxRateId)
//   static ProceedsAccountInput ProceedsAccountInput.From(JsonElement root)   -> lenient: wrong JSON types count as absent
//   string? ProceedsAccountInput.TrimmedName
//   IReadOnlyDictionary<string, string[]> Validate()                           -> field -> one code
//   public sealed record ProceedsAccountUpdateInput(string? Name, IReadOnlyList<string> NotChangeable)
//   static ProceedsAccountUpdateInput From(JsonElement root)                   -> NotChangeable = accountNumber / taxRateId present in the body
//   string? TrimmedName; IReadOnlyDictionary<string, string[]> Validate()
public sealed class ProceedsAccountInputTests
{
    private static ProceedsAccountInput Create(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ProceedsAccountInput.From(document.RootElement);
    }

    private static ProceedsAccountUpdateInput Update(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ProceedsAccountUpdateInput.From(document.RootElement);
    }

    private static string Valid(string accountNumber = "4020", string name = "\"Erlöse 20 %\"") =>
        $"{{\"accountNumber\":{accountNumber},\"name\":{name},\"taxRateId\":\"{Guid.NewGuid()}\"}}";

    [Fact]
    public void Validate_ValidInput_HasNoErrors()
    {
        Assert.Empty(Create(Valid()).Validate());
    }

    [Theory]
    [InlineData("4000")]
    [InlineData("4999")]
    [InlineData("4020.0")]
    public void Validate_AccountNumberInRange_IsValid(string number)
    {
        Assert.DoesNotContain("accountNumber", Create(Valid(number)).Validate().Keys);
    }

    [Theory]
    [InlineData("{\"name\":\"A\",\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"accountNumber\":null,\"name\":\"A\"}")]
    [InlineData("{\"accountNumber\":\"4020\",\"name\":\"A\"}")]
    [InlineData("{\"accountNumber\":true,\"name\":\"A\"}")]
    public void Validate_AccountNumberMissingNullStringOrBoolean_IsRequired(string json)
    {
        Assert.Equal(["required"], Create(json).Validate()["accountNumber"]);
    }

    [Fact]
    public void Validate_AccountNumberWithFraction_IsInvalidFormat()
    {
        Assert.Equal(["invalidFormat"], Create(Valid("4020.5")).Validate()["accountNumber"]);
    }

    [Theory]
    [InlineData("3999")]
    [InlineData("5000")]
    [InlineData("400")]
    [InlineData("40200")]
    [InlineData("-4020")]
    [InlineData("0")]
    [InlineData("1e40")]
    public void Validate_AccountNumberOutsideFourThousand_IsOutOfRange(string number)
    {
        Assert.Equal(["outOfRange"], Create(Valid(number)).Validate()["accountNumber"]);
    }

    [Theory]
    [InlineData("{\"accountNumber\":4020,\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"accountNumber\":4020,\"name\":null,\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"\",\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"   \",\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"accountNumber\":4020,\"name\":5,\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}")]
    public void Validate_NameMissingBlankOrNotAString_IsRequired(string json)
    {
        Assert.Equal(["required"], Create(json).Validate()["name"]);
    }

    [Fact]
    public void Validate_Name_IsTrimmed()
    {
        var input = Create(Valid(name: "\"  Erlöse 20 %  \""));

        Assert.Equal("Erlöse 20 %", input.TrimmedName);
        Assert.Empty(input.Validate());
    }

    [Fact]
    public void Validate_NameOfExactlyHundredCharacters_IsValid_AfterTrimming()
    {
        var name = new string('a', 100);

        Assert.Empty(Create(Valid(name: $"\"  {name} \"")).Validate());
    }

    [Fact]
    public void Validate_NameOfHundredAndOneCharacters_IsTooLong()
    {
        var name = new string('a', 101);

        Assert.Equal(["tooLong"], Create(Valid(name: $"\"{name}\"")).Validate()["name"]);
    }

    [Theory]
    [InlineData("a\\u0000b")]
    [InlineData("a\\u001Fb")]
    [InlineData("a\\u007Fb")]
    [InlineData("a\\nb")]
    [InlineData("a\\tb")]
    public void Validate_NameWithControlCharacters_IsInvalidCharacters(string escaped)
    {
        Assert.Equal(["invalidCharacters"], Create(Valid(name: $"\"{escaped}\"")).Validate()["name"]);
    }

    [Theory]
    [InlineData("{\"accountNumber\":4020,\"name\":\"A\"}")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"A\",\"taxRateId\":null}")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"A\",\"taxRateId\":5}")]
    [InlineData("{\"accountNumber\":4020,\"name\":\"A\",\"taxRateId\":\"not-a-guid\"}")]
    public void Validate_TaxRateIdMissingOrNotAGuid_IsRequired(string json)
    {
        Assert.Equal(["required"], Create(json).Validate()["taxRateId"]);
    }

    [Fact]
    public void Validate_AllFieldErrorsAreReturnedTogether()
    {
        var errors = Create("{}").Validate();

        Assert.Equal(["accountNumber", "name", "taxRateId"], errors.Keys.OrderBy(k => k));
    }

    [Fact]
    public void Update_OnlyName_IsValid_AndTrimmed()
    {
        var input = Update("{\"name\":\"  Neu  \"}");

        Assert.Empty(input.Validate());
        Assert.Equal("Neu", input.TrimmedName);
    }

    [Theory]
    [InlineData("{\"name\":\"A\",\"accountNumber\":4020}", "accountNumber")]
    [InlineData("{\"name\":\"A\",\"accountNumber\":null}", "accountNumber")]
    [InlineData("{\"name\":\"A\",\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}", "taxRateId")]
    [InlineData("{\"name\":\"A\",\"taxRateId\":null}", "taxRateId")]
    public void Update_FixedPropertyPresent_IsNotChangeable_EvenWithTheCurrentValue(string json, string field)
    {
        var errors = Update(json).Validate();

        Assert.Equal(["notChangeable"], errors[field]);
        Assert.Single(errors);
    }

    [Fact]
    public void Update_BothFixedPropertiesAndNoName_ReportsAllThree()
    {
        var errors = Update("{\"accountNumber\":4020,\"taxRateId\":\"00000000-0000-0000-0000-000000000001\"}").Validate();

        Assert.Equal(["notChangeable"], errors["accountNumber"]);
        Assert.Equal(["notChangeable"], errors["taxRateId"]);
        Assert.Equal(["required"], errors["name"]);
    }

    [Theory]
    [InlineData("{}", "required")]
    [InlineData("{\"name\":\"\"}", "required")]
    [InlineData("{\"name\":7}", "required")]
    public void Update_NameMissingOrBlank_IsRequired(string json, string code)
    {
        Assert.Equal([code], Update(json).Validate()["name"]);
    }

    [Fact]
    public void Update_NameTooLongOrWithControlCharacters_IsRefused()
    {
        Assert.Equal(["tooLong"], Update($"{{\"name\":\"{new string('a', 101)}\"}}").Validate()["name"]);
        Assert.Equal(["invalidCharacters"], Update("{\"name\":\"a\\u0001\"}").Validate()["name"]);
    }
}
