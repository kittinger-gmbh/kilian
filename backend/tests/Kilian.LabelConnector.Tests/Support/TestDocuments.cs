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

    /// <summary>A receipt job: the given pages (default one) and the document name the API sends.</summary>
    public static LabelJobDocument Receipt(string? documentName = "KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042 Kassa 1", params byte[][] pages) =>
        new()
        {
            Kind = JobKind.Receipt,
            Pages = pages.Length == 0 ? [[0x50, 0x34, 0x0A]] : pages,
            DocumentName = documentName,
        };
}
