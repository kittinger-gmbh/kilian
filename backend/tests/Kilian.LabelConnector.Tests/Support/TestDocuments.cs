namespace Kilian.LabelConnector.Tests;

/// <summary>Job documents for the tests, built from the golden images.</summary>
internal static class TestDocuments
{
    public static LabelFormat Format(double widthMm = 25.4, int dpi = 300) =>
        new() { WidthMm = widthMm, HeightMm = 25.4, Dpi = dpi };

    /// <summary>One article: the Ean13 golden label, <paramref name="copies"/> times.</summary>
    public static LabelJobDocument Single(int copies = 1, double widthMm = 25.4, int dpi = 300) =>
        new()
        {
            Format = Format(widthMm, dpi),
            Labels = [new LabelJobEntry { Copies = copies, Image = Golden.Read(Golden.Ean13) }],
        };

    public static LabelJobDocument Of(params LabelJobEntry[] labels) =>
        new() { Format = Format(), Labels = labels };
}
