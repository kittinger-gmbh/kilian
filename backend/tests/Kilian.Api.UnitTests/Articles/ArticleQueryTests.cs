using System.Globalization;
using Kilian.Api.Articles;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Kilian.Api.UnitTests.Articles;

// Assumed API (implemented by T052):
//   public static ArticleQuery ArticleQuery.Parse(IQueryCollection query)   -> never throws; invalid values become field errors
//   ArticleQuery: ArticleCriteria Criteria; IReadOnlyDictionary<string, string[]> Errors; bool IsValid
//   ArticleCriteria: string? Search; IReadOnlyList<string> NameWords; Guid? VendorId; Guid? CategoryId;
//       decimal? SellingPriceFrom; decimal? SellingPriceTo; decimal? BuyingPriceFrom; decimal? BuyingPriceTo; string? Ean;
//       ArticleStatusFilter Status (Active | Inactive | All); int Page
//   An absent or empty parameter counts as absent. A repeated parameter uses its first value.
public sealed class ArticleQueryTests
{
    private const string VendorId = "00000000-0000-0000-0000-00000000000a";
    private const string CategoryId = "00000000-0000-0000-0000-00000000000b";

    private static ArticleQuery Parse(params (string Key, string Value)[] pairs)
    {
        var values = pairs
            .GroupBy(pair => pair.Key)
            .ToDictionary(group => group.Key, group => new StringValues(group.Select(pair => pair.Value).ToArray()));
        return ArticleQuery.Parse(new QueryCollection(values));
    }

    private static ArticleQuery Parse(string key, string value) => Parse((key, value));

    [Fact]
    public void Parse_NoParameters_UsesTheDefaults()
    {
        var query = Parse();

        Assert.True(query.IsValid);
        Assert.Empty(query.Errors);
        Assert.Null(query.Criteria.Search);
        Assert.Empty(query.Criteria.NameWords);
        Assert.Null(query.Criteria.VendorId);
        Assert.Null(query.Criteria.CategoryId);
        Assert.Null(query.Criteria.SellingPriceFrom);
        Assert.Null(query.Criteria.SellingPriceTo);
        Assert.Null(query.Criteria.BuyingPriceFrom);
        Assert.Null(query.Criteria.BuyingPriceTo);
        Assert.Null(query.Criteria.Ean);
        Assert.Equal(ArticleStatusFilter.Active, query.Criteria.Status);
        Assert.Equal(1, query.Criteria.Page);
    }

    [Fact]
    public void Parse_EmptyOrBlankParameters_AreAbsent()
    {
        var query = Parse(
            ("q", ""),
            ("name", "   "),
            ("vendorId", ""),
            ("categoryId", " "),
            ("sellingPriceFrom", ""),
            ("sellingPriceTo", ""),
            ("status", ""),
            ("page", ""));

        Assert.True(query.IsValid);
        Assert.Null(query.Criteria.Search);
        Assert.Empty(query.Criteria.NameWords);
        Assert.Null(query.Criteria.VendorId);
        Assert.Equal(ArticleStatusFilter.Active, query.Criteria.Status);
        Assert.Equal(1, query.Criteria.Page);
    }

    [Fact]
    public void Parse_Search_IsTrimmed()
    {
        var query = Parse("q", "  4006 381  ");

        Assert.True(query.IsValid);
        Assert.Equal("4006 381", query.Criteria.Search);
    }

    [Fact]
    public void Parse_SearchOf200Characters_IsValid_AndOf201_IsTooLong()
    {
        Assert.True(Parse("q", new string('a', 200)).IsValid);

        var query = Parse("q", new string('a', 201));

        Assert.Equal(["tooLong"], query.Errors["q"]);
    }

    [Fact]
    public void Parse_Name_IsSplitIntoWords_InAnyWhitespace()
    {
        var query = Parse("name", "  Stumpenkerze \t rot  ");

        Assert.True(query.IsValid);
        Assert.Equal(["Stumpenkerze", "rot"], query.Criteria.NameWords);
    }

    [Fact]
    public void Parse_NameOfTenWords_IsValid()
    {
        var query = Parse("name", "a b c d e f g h i j");

        Assert.True(query.IsValid);
        Assert.Equal(10, query.Criteria.NameWords.Count);
    }

    [Fact]
    public void Parse_NameOfElevenWords_IsTooManyWords()
    {
        var query = Parse("name", "a b c d e f g h i j k");

        Assert.Equal(["tooManyWords"], query.Errors["name"]);
    }

    [Fact]
    public void Parse_NameOver200Characters_IsTooLong()
    {
        var query = Parse("name", new string('a', 201));

        Assert.Equal(["tooLong"], query.Errors["name"]);
    }

    [Fact]
    public void Parse_VendorIdAndCategoryId_AreGuids()
    {
        var query = Parse(("vendorId", VendorId), ("categoryId", CategoryId));

        Assert.True(query.IsValid);
        Assert.Equal(Guid.Parse(VendorId), query.Criteria.VendorId);
        Assert.Equal(Guid.Parse(CategoryId), query.Criteria.CategoryId);
    }

    [Theory]
    [InlineData("vendorId", "not-a-guid")]
    [InlineData("categoryId", "12345")]
    public void Parse_NoGuid_IsInvalidValue(string key, string value)
    {
        var query = Parse(key, value);

        Assert.Equal(["invalidValue"], query.Errors[key]);
    }

    [Theory]
    [InlineData("active", ArticleStatusFilter.Active)]
    [InlineData("inactive", ArticleStatusFilter.Inactive)]
    [InlineData("all", ArticleStatusFilter.All)]
    public void Parse_Status_KnownValues(string value, ArticleStatusFilter expected)
    {
        var query = Parse("status", value);

        Assert.True(query.IsValid);
        Assert.Equal(expected, query.Criteria.Status);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("1")]
    public void Parse_Status_OtherValue_IsInvalidValue(string value)
    {
        var query = Parse("status", value);

        Assert.Equal(["invalidValue"], query.Errors["status"]);
        Assert.Equal(ArticleStatusFilter.Active, query.Criteria.Status);
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("120", 120)]
    public void Parse_Page_Number(string value, int expected)
    {
        var query = Parse("page", value);

        Assert.True(query.IsValid);
        Assert.Equal(expected, query.Criteria.Page);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Parse_Page_BelowOne_IsOutOfRange(string value)
    {
        var query = Parse("page", value);

        Assert.Equal(["outOfRange"], query.Errors["page"]);
        Assert.Equal(1, query.Criteria.Page);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("2e3")]
    public void Parse_Page_NotAWholeNumber_IsInvalidNumber(string value)
    {
        var query = Parse("page", value);

        Assert.Equal(["invalidNumber"], query.Errors["page"]);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("12.5", 12.5)]
    [InlineData("99999.99", 99999.99)]
    [InlineData("3.10", 3.1)]
    public void Parse_SellingPriceFrom_InRange_IsParsed(string value, double expected)
    {
        var query = Parse("sellingPriceFrom", value);

        Assert.True(query.IsValid);
        Assert.Equal((decimal)expected, query.Criteria.SellingPriceFrom);
    }

    [Theory]
    [InlineData("abc", "invalidNumber")]
    [InlineData("1,5", "invalidNumber")]
    [InlineData("12.345", "invalidNumber")]
    [InlineData("-0.01", "outOfRange")]
    [InlineData("-5", "outOfRange")]
    [InlineData("100000", "outOfRange")]
    [InlineData("99999.001", "invalidNumber")]
    [InlineData("99999.991", "outOfRange")]
    public void Parse_SellingPrice_InvalidValues(string value, string code)
    {
        var query = Parse("sellingPriceTo", value);

        Assert.Equal([code], query.Errors["sellingPriceTo"]);
        Assert.Null(query.Criteria.SellingPriceTo);
    }

    [Fact]
    public void Parse_PriceRange_EqualBounds_AreValid()
    {
        var query = Parse(("sellingPriceFrom", "5"), ("sellingPriceTo", "5"));

        Assert.True(query.IsValid);
        Assert.Equal(5m, query.Criteria.SellingPriceFrom);
        Assert.Equal(5m, query.Criteria.SellingPriceTo);
    }

    [Fact]
    public void Parse_PriceRange_FromAboveTo_IsRangeReversed_OnTheFromField()
    {
        var query = Parse(("sellingPriceFrom", "10"), ("sellingPriceTo", "5"));

        Assert.Equal(["rangeReversed"], query.Errors["sellingPriceFrom"]);
        Assert.False(query.Errors.ContainsKey("sellingPriceTo"));
        Assert.False(query.IsValid);
    }

    [Fact]
    public void Parse_OnePriceBound_IsValidWithoutTheOther()
    {
        var from = Parse("sellingPriceFrom", "10");
        var to = Parse("sellingPriceTo", "10");

        Assert.True(from.IsValid);
        Assert.Equal(10m, from.Criteria.SellingPriceFrom);
        Assert.Null(from.Criteria.SellingPriceTo);
        Assert.True(to.IsValid);
        Assert.Equal(10m, to.Criteria.SellingPriceTo);
        Assert.Null(to.Criteria.SellingPriceFrom);
    }

    [Fact]
    public void Parse_RepeatedParameter_UsesTheFirstValue()
    {
        var query = Parse(("page", "2"), ("page", "7"));

        Assert.Equal(2, query.Criteria.Page);
    }

    [Fact]
    public void Parse_Combined_KeepsEveryCriterion()
    {
        var query = Parse(
            ("q", "kerze"),
            ("name", "rot gross"),
            ("vendorId", VendorId),
            ("categoryId", CategoryId),
            ("sellingPriceFrom", "1.5"),
            ("sellingPriceTo", "20"),
            ("status", "all"),
            ("page", "4"));

        Assert.True(query.IsValid);
        Assert.Equal("kerze", query.Criteria.Search);
        Assert.Equal(["rot", "gross"], query.Criteria.NameWords);
        Assert.Equal(Guid.Parse(VendorId), query.Criteria.VendorId);
        Assert.Equal(Guid.Parse(CategoryId), query.Criteria.CategoryId);
        Assert.Equal(1.5m, query.Criteria.SellingPriceFrom);
        Assert.Equal(20m, query.Criteria.SellingPriceTo);
        Assert.Equal(ArticleStatusFilter.All, query.Criteria.Status);
        Assert.Equal(4, query.Criteria.Page);
    }

    [Fact]
    public void Parse_SeveralInvalidParameters_ReportEachField()
    {
        var query = Parse(("name", "a b c d e f g h i j k"), ("status", "x"), ("page", "0"));

        Assert.Equal(3, query.Errors.Count);
        Assert.Equal(["tooManyWords"], query.Errors["name"]);
        Assert.Equal(["invalidValue"], query.Errors["status"]);
        Assert.Equal(["outOfRange"], query.Errors["page"]);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1.5", 1.5)]
    [InlineData("99999.99", 99999.99)]
    public void Parse_BuyingPriceFrom_InRange_IsParsed(string value, double expected)
    {
        var query = Parse("buyingPriceFrom", value);

        Assert.True(query.IsValid);
        Assert.Equal((decimal)expected, query.Criteria.BuyingPriceFrom);
    }

    [Theory]
    [InlineData("abc", "invalidNumber")]
    [InlineData("12.345", "invalidNumber")]
    [InlineData("-0.01", "outOfRange")]
    [InlineData("100000", "outOfRange")]
    public void Parse_BuyingPrice_InvalidValues(string value, string code)
    {
        var query = Parse("buyingPriceTo", value);

        Assert.Equal([code], query.Errors["buyingPriceTo"]);
        Assert.Null(query.Criteria.BuyingPriceTo);
    }

    [Fact]
    public void Parse_BuyingPriceRange_FromAboveTo_IsRangeReversed_OnTheFromField()
    {
        var query = Parse(("buyingPriceFrom", "10"), ("buyingPriceTo", "5"));

        Assert.Equal(["rangeReversed"], query.Errors["buyingPriceFrom"]);
        Assert.False(query.Errors.ContainsKey("buyingPriceTo"));
        Assert.False(query.IsValid);
    }

    [Fact]
    public void Parse_BuyingAndSellingRanges_AreCheckedSeparately()
    {
        // Buying 10 to 20 and selling 1 to 5 are both valid ranges; they do not need to fit into each other.
        var query = Parse(("buyingPriceFrom", "10"), ("buyingPriceTo", "20"), ("sellingPriceFrom", "1"), ("sellingPriceTo", "5"));

        Assert.True(query.IsValid);
        Assert.Equal(10m, query.Criteria.BuyingPriceFrom);
        Assert.Equal(20m, query.Criteria.BuyingPriceTo);
        Assert.Equal(1m, query.Criteria.SellingPriceFrom);
        Assert.Equal(5m, query.Criteria.SellingPriceTo);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("400638?33393?")]
    [InlineData("4006381333931")]
    [InlineData("?????????????")]
    [InlineData("0?")]
    public void Parse_Ean_DigitsAndQuestionMarks_UpToThirteen_AreKept(string value)
    {
        var query = Parse("ean", value);

        Assert.True(query.IsValid);
        Assert.Equal(value, query.Criteria.Ean);
    }

    [Theory]
    [InlineData("40063a")]
    [InlineData("400 638")]
    [InlineData("400-638")]
    [InlineData("4006381333931?")]
    [InlineData("abc")]
    [InlineData("?x")]
    public void Parse_Ean_OtherCharactersOrMoreThanThirteen_IsInvalidPattern(string value)
    {
        var query = Parse("ean", value);

        Assert.Equal(["invalidPattern"], query.Errors["ean"]);
        Assert.Null(query.Criteria.Ean);
    }

    [Fact]
    public void Parse_Ean_Blank_IsAbsent()
    {
        var query = Parse("ean", "   ");

        Assert.True(query.IsValid);
        Assert.Null(query.Criteria.Ean);
    }
}
