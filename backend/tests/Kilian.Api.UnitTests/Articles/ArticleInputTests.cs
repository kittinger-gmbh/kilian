using System.Text.Json;
using Kilian.Api.Articles;

namespace Kilian.Api.UnitTests.Articles;

// Assumed API (implemented by T024):
//   public sealed record ArticleInput(string? Name, Guid? VendorId, Guid? CategoryId, decimal? BuyingPrice, decimal? SellingPrice,
//       IReadOnlyList<string> Eans, bool GenerateCustomEan)
//   static ArticleInput From(JsonElement root)   -> lenient: wrong JSON types count as absent; eans absent = empty list
//   string? TrimmedName; IReadOnlyDictionary<string, string[]> Validate()   -> field -> one code
public sealed class ArticleInputTests
{
    private static readonly Guid VendorId = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid CategoryId = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static ArticleInput Create(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ArticleInput.From(document.RootElement);
    }

    private static string Valid(string name = "\"Stumpenkerze rot\"", string buying = "3.98", string selling = "10", string extra = "") =>
        $"{{\"name\":{name},\"vendorId\":\"{VendorId}\",\"categoryId\":\"{CategoryId}\",\"buyingPrice\":{buying},\"sellingPrice\":{selling},\"eans\":[]{extra}}}";

    [Fact]
    public void Validate_ValidInput_HasNoErrors_AndKeepsTheValues()
    {
        var input = Create(Valid());

        Assert.Empty(input.Validate());
        Assert.Equal(VendorId, input.VendorId);
        Assert.Equal(CategoryId, input.CategoryId);
        Assert.Equal(3.98m, input.BuyingPrice);
        Assert.Equal(10m, input.SellingPrice);
        Assert.False(input.GenerateCustomEan);
    }

    [Fact]
    public void Validate_Name_IsTrimmed()
    {
        var input = Create(Valid("\"  Stumpenkerze rot  \""));

        Assert.Equal("Stumpenkerze rot", input.TrimmedName);
        Assert.Empty(input.Validate());
    }

    [Theory]
    [InlineData("{\"vendorId\":\"00000000-0000-0000-0000-00000000000a\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}")]
    [InlineData("{\"name\":null,\"vendorId\":\"00000000-0000-0000-0000-00000000000a\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}")]
    [InlineData("{\"name\":\"\",\"vendorId\":\"00000000-0000-0000-0000-00000000000a\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}")]
    [InlineData("{\"name\":\"   \",\"vendorId\":\"00000000-0000-0000-0000-00000000000a\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}")]
    [InlineData("{\"name\":5,\"vendorId\":\"00000000-0000-0000-0000-00000000000a\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}")]
    public void Validate_NameMissingOrBlank_IsRequired(string json)
    {
        Assert.Equal(["required"], Create(json).Validate()["name"]);
    }

    [Fact]
    public void Validate_NameOf200Characters_IsValid_AndOf201_IsTooLong()
    {
        Assert.Empty(Create(Valid($"\"{new string('a', 200)}\"")).Validate());
        Assert.Equal(["tooLong"], Create(Valid($"\"{new string('a', 201)}\"")).Validate()["name"]);
    }

    [Theory]
    [InlineData("a\\u0001b")]
    [InlineData("Zeile\\nzwei")]
    public void Validate_NameWithControlCharacters_IsInvalidCharacters(string name)
    {
        Assert.Equal(["invalidCharacters"], Create(Valid($"\"{name}\"")).Validate()["name"]);
    }

    [Theory]
    [InlineData("{\"name\":\"x\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}", "vendorId")]
    [InlineData("{\"name\":\"x\",\"vendorId\":\"not-a-guid\",\"categoryId\":\"00000000-0000-0000-0000-00000000000b\",\"buyingPrice\":1,\"sellingPrice\":1}", "vendorId")]
    [InlineData("{\"name\":\"x\",\"vendorId\":\"00000000-0000-0000-0000-00000000000a\",\"buyingPrice\":1,\"sellingPrice\":1}", "categoryId")]
    public void Validate_VendorOrCategoryMissing_IsRequired(string json, string field)
    {
        Assert.Equal(["required"], Create(json).Validate()[field]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"3,98\"")]
    [InlineData("\"abc\"")]
    public void Validate_PriceNullOrNotANumber_CountsAsAbsent_AndIsLeftToTheService(string price)
    {
        // Whether a price is required depends on the category (feature 017), which only the service knows.
        Assert.Empty(Create(Valid(buying: price)).Validate());
        Assert.Empty(Create(Valid(selling: price)).Validate());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("-0.01")]
    [InlineData("100000")]
    [InlineData("1e30")]
    public void Validate_PriceZeroNegativeOrAboveTheLimit_IsOutOfRange(string price)
    {
        Assert.Equal(["outOfRange"], Create(Valid(buying: price)).Validate()["buyingPrice"]);
        Assert.Equal(["outOfRange"], Create(Valid(selling: price)).Validate()["sellingPrice"]);
    }

    [Theory]
    [InlineData("3.985")]
    [InlineData("0.001")]
    public void Validate_PriceWithMoreThanTwoDecimals_IsTooManyDecimals(string price)
    {
        Assert.Equal(["tooManyDecimals"], Create(Valid(buying: price)).Validate()["buyingPrice"]);
        Assert.Equal(["tooManyDecimals"], Create(Valid(selling: price)).Validate()["sellingPrice"]);
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("99999.99")]
    [InlineData("1")]
    public void Validate_PriceWithAtMostTwoDecimalsInRange_IsAccepted(string price)
    {
        Assert.Empty(Create(Valid(buying: price, selling: price)).Validate());
    }

    [Fact]
    public void From_EansAbsent_IsAnEmptyList()
    {
        var input = Create($"{{\"name\":\"x\",\"vendorId\":\"{VendorId}\",\"categoryId\":\"{CategoryId}\",\"buyingPrice\":1,\"sellingPrice\":1}}");

        Assert.Empty(input.Eans);
        Assert.Empty(input.Validate());
    }

    [Fact]
    public void From_ReadsEansAndGenerateCustomEan()
    {
        var input = Create(Valid(extra: ",\"generateCustomEan\":true").Replace("\"eans\":[]", "\"eans\":[\"4006381333931\"]"));

        Assert.Equal(["4006381333931"], input.Eans);
        Assert.True(input.GenerateCustomEan);
    }

    [Fact]
    public void From_UnknownPropertiesAreIgnored()
    {
        var input = Create(Valid(extra: ",\"isActive\":false,\"id\":\"00000000-0000-0000-0000-0000000000ff\",\"notes\":{}"));

        Assert.Empty(input.Validate());
        Assert.Equal(VendorId, input.VendorId);
    }
}
