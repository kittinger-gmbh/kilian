using Kilian.Import.Mapping;

namespace Kilian.Import.Tests.Mapping;

/// <summary>Names from the old system: trimmed, control characters removed, empty becomes null.</summary>
public sealed class TextCleanerTests
{
    [Fact]
    public void PlainTextIsKeptAndReportsNoChange()
    {
        var cleaned = TextCleaner.Clean("Dekoherz gelb");

        Assert.Equal("Dekoherz gelb", cleaned.Text);
        Assert.False(cleaned.ControlCharactersRemoved);
    }

    [Fact]
    public void SurroundingWhitespaceIsTrimmedWithoutCountingAsRemoval()
    {
        var cleaned = TextCleaner.Clean("  Schaut  ");

        Assert.Equal("Schaut", cleaned.Text);
        Assert.False(cleaned.ControlCharactersRemoved);
    }

    [Fact]
    public void ControlCharactersAreRemovedAndReported()
    {
        var cleaned = TextCleaner.Clean("Ab\u0000c\u001Fd\u007Fe");

        Assert.Equal("Abcde", cleaned.Text);
        Assert.True(cleaned.ControlCharactersRemoved);
    }

    [Fact]
    public void ControlCharacterAtTheEdgeIsRemovedBeforeTrimming()
    {
        var cleaned = TextCleaner.Clean("\u0001 Schaut \u0002");

        Assert.Equal("Schaut", cleaned.Text);
        Assert.True(cleaned.ControlCharactersRemoved);
    }

    [Fact]
    public void EmptyAfterCleaningBecomesNull()
    {
        var cleaned = TextCleaner.Clean(" \u0000 \t ");

        Assert.Null(cleaned.Text);
        Assert.True(cleaned.ControlCharactersRemoved);
    }

    [Fact]
    public void NullAndEmptyBecomeNull()
    {
        Assert.Null(TextCleaner.Clean(null).Text);
        Assert.Null(TextCleaner.Clean("").Text);
    }

    [Fact]
    public void UmlautsAreKept()
    {
        Assert.Equal("Shöpping Verkauf", TextCleaner.Clean("Shöpping Verkauf").Text);
    }
}
