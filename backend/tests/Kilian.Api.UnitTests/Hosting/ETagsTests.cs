using Kilian.Api.Hosting;

namespace Kilian.Api.UnitTests.Hosting;

/// <summary>
/// Assumed API (research R4), implemented by T009:
/// <list type="bullet">
/// <item><c>string ETags.Format(byte[] rowVersion)</c>: 8-byte rowversion to a quoted, upper-case 16-hex-digit strong ETag.</item>
/// <item><c>bool ETags.TryParse(string etag, out byte[] rowVersion)</c>: exactly one strong ETag back to the 8 bytes.</item>
/// <item><c>IfMatchResult ETags.ParseIfMatch(string? header, out byte[] rowVersion)</c>: reads the <c>If-Match</c> header value.
/// <c>IfMatchResult</c> is an enum in <c>Kilian.Api.Hosting</c> with members <c>Missing</c>, <c>Malformed</c>, <c>Valid</c>.</item>
/// </list>
/// </summary>
public sealed class ETagsTests
{
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xD1];

    [Fact]
    public void Format_QuotesTheRowVersionAsSixteenHexDigits() =>
        Assert.Equal("\"00000000000007D1\"", ETags.Format(RowVersion));

    [Fact]
    public void Format_ThenTryParse_RoundTripsTheRowVersion()
    {
        var etag = ETags.Format(RowVersion);

        Assert.True(ETags.TryParse(etag, out var parsed));
        Assert.Equal(RowVersion, parsed);
    }

    [Fact]
    public void Format_RejectsRowVersionsThatAreNotEightBytes() =>
        Assert.ThrowsAny<ArgumentException>(() => ETags.Format([1, 2, 3]));

    [Theory]
    [InlineData("00000000000007D1")]
    [InlineData("\"00000000000007D")]
    [InlineData("\"0000000000000007D1\"")]
    [InlineData("\"ZZZZZZZZZZZZZZZZ\"")]
    [InlineData("W/\"00000000000007D1\"")]
    [InlineData("\"00000000000007D1\", \"00000000000007D2\"")]
    public void TryParse_RejectsAnythingThatIsNotOneStrongETag(string etag) =>
        Assert.False(ETags.TryParse(etag, out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseIfMatch_MissingHeader_IsMissing(string? header)
    {
        var result = ETags.ParseIfMatch(header, out _);

        Assert.Equal(IfMatchResult.Missing, result);
    }

    [Fact]
    public void ParseIfMatch_Wildcard_IsMissingBecauseItWouldBypassTheCheck()
    {
        var result = ETags.ParseIfMatch("*", out _);

        Assert.Equal(IfMatchResult.Missing, result);
    }

    [Fact]
    public void ParseIfMatch_WeakETag_IsRejected()
    {
        var result = ETags.ParseIfMatch("W/\"00000000000007D1\"", out _);

        Assert.Equal(IfMatchResult.Malformed, result);
    }

    [Theory]
    [InlineData("\"00000000000007D1\", \"00000000000007D2\"")]
    [InlineData("\"00000000000007D1\",\"00000000000007D1\"")]
    [InlineData("\"00000000000007D1\", *")]
    public void ParseIfMatch_SeveralValues_AreRejected(string header)
    {
        var result = ETags.ParseIfMatch(header, out _);

        Assert.Equal(IfMatchResult.Malformed, result);
    }

    [Theory]
    [InlineData("00000000000007D1")]
    [InlineData("\"not-hex\"")]
    [InlineData("\"00000000000007D1")]
    public void ParseIfMatch_MalformedValue_IsRejected(string header)
    {
        var result = ETags.ParseIfMatch(header, out _);

        Assert.Equal(IfMatchResult.Malformed, result);
    }

    [Fact]
    public void ParseIfMatch_ExactlyOneStrongETag_IsAcceptedWithItsRowVersion()
    {
        var result = ETags.ParseIfMatch("\"00000000000007D1\"", out var rowVersion);

        Assert.Equal(IfMatchResult.Valid, result);
        Assert.Equal(RowVersion, rowVersion);
    }
}
