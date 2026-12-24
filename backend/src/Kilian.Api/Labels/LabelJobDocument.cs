using System.IO.Compression;
using System.Text.Json;

namespace Kilian.Api.Labels;

/// <summary>One entry of the job document: a label image (binary PBM) and its number of copies (research R5).</summary>
public sealed record LabelJobEntry(int Copies, byte[] Pbm);

/// <summary>
/// The job document the connector fetches (contracts/connector.md, schema <c>LabelJobDocument</c>): the label format and one entry per
/// article, each with its copies and the base64 PBM. The endpoint compresses it with <see cref="ToGzip"/>; there is no global response
/// compression.
/// </summary>
public static class LabelJobDocument
{
    /// <summary>The JSON document: the <c>format</c> block (25.4 mm × 25.4 mm, 300 dpi) and one <c>labels</c> entry per item, in order.</summary>
    public static string ToJson(IReadOnlyList<LabelJobEntry> labels)
    {
        var format = LabelFormat.S0929120;
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", "labels");
            writer.WriteStartObject("format");
            writer.WriteNumber("widthMm", format.WidthMm);
            writer.WriteNumber("heightMm", format.HeightMm);
            writer.WriteNumber("dpi", format.Dpi);
            writer.WriteEndObject();
            writer.WriteStartArray("labels");
            foreach (var label in labels)
            {
                writer.WriteStartObject();
                writer.WriteNumber("copies", label.Copies);
                writer.WriteString("image", Convert.ToBase64String(label.Pbm));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>The same document, gzip-compressed (<c>Content-Encoding: gzip</c>).</summary>
    public static byte[] ToGzip(IReadOnlyList<LabelJobEntry> labels)
    {
        var json = System.Text.Encoding.UTF8.GetBytes(ToJson(labels));
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        {
            gzip.Write(json);
        }

        return output.ToArray();
    }
}
