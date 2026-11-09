using System.Text;

namespace Kilian.Import.Mapping;

/// <summary>The cleaned text and whether control characters had to be removed (check <c>textCleaned</c>).</summary>
/// <param name="Text">The cleaned text; null when nothing is left.</param>
/// <param name="ControlCharactersRemoved">True when a control character (U+0000–U+001F, U+007F) was removed.</param>
public sealed record CleanedText(string? Text, bool ControlCharactersRemoved);

/// <summary>
/// Cleans names and texts from the old system: control characters are removed, the rest is trimmed, and an empty result is null.
/// </summary>
public static class TextCleaner
{
    /// <summary>Cleans one text.</summary>
    /// <param name="input">The text as read; may be null.</param>
    /// <returns>The cleaned text and whether a control character was removed.</returns>
    public static CleanedText Clean(string? input)
    {
        if (input is null)
        {
            return new CleanedText(null, false);
        }

        var builder = new StringBuilder(input.Length);
        var removed = false;
        foreach (var character in input)
        {
            if (character <= '\u001F' || character == '\u007F')
            {
                removed = true;
                continue;
            }

            builder.Append(character);
        }

        var text = builder.ToString().Trim();
        return new CleanedText(text.Length == 0 ? null : text, removed);
    }
}
