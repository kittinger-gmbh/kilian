using Kilian.Api.Hosting;

namespace Kilian.Api.UnitTests.Hosting;

/// <summary>The <c>dir</c> query parameter of the sortable lists (specs/008-list-sorting research R1).</summary>
public sealed class SortDirectionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("asc")]
    [InlineData("ASC")]
    public void TryParse_AbsentBlankOrAsc_IsAscending(string? value)
    {
        Assert.True(SortDirections.TryParse(value, out var direction));
        Assert.Equal(SortDirection.Asc, direction);
    }

    [Theory]
    [InlineData("desc")]
    [InlineData("DESC")]
    [InlineData(" desc ")]
    public void TryParse_Desc_IsDescending(string value)
    {
        Assert.True(SortDirections.TryParse(value, out var direction));
        Assert.Equal(SortDirection.Desc, direction);
    }

    [Theory]
    [InlineData("up")]
    [InlineData("ascending")]
    [InlineData("1")]
    public void TryParse_AnythingElse_IsInvalid(string value)
    {
        Assert.False(SortDirections.TryParse(value, out _));
    }
}
