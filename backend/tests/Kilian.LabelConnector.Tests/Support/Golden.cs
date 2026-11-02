namespace Kilian.LabelConnector.Tests;

/// <summary>The three golden label images, copied from Kilian.Api.UnitTests/Labels/Golden (KILIAN's renderer output).</summary>
internal static class Golden
{
    public const string Ean13 = "ean13-4006381333931-price-9-90.pbm";

    public const string CustomEan13 = "ean13-2100000000012-price-99999-99.pbm";

    public const string Ean8 = "ean8-96385074-price-1234-50.pbm";

    public static readonly string[] All = [Ean13, CustomEan13, Ean8];

    public static byte[] Read(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Golden", name));
}
