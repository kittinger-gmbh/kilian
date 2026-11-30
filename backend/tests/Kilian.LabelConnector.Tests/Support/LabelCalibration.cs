using System.Text.Json;

namespace Kilian.LabelConnector.Tests;

/// <summary>
/// The calibration job document for the printer spike (quickstart, "Printer spike"): a 300 × 300 px frame at the image edges,
/// the 1 mm safe area, a 10-px ruler on both axes, then the three golden labels. The connector reads it with
/// <c>--file</c>, so it has the same shape as a job document.
/// </summary>
internal static class LabelCalibration
{
    private const int Size = 300;
    private const int SafeAreaPx = 12;
    private const int RulerStepPx = 10;

    public static byte[] Frame() => PbmFactory.Create(Size, Size, IsFrameOrRuler);

    private static bool IsFrameOrRuler(int x, int y)
    {
        if (x == 0 || y == 0 || x == Size - 1 || y == Size - 1)
        {
            return true;
        }

        if (x == SafeAreaPx || y == SafeAreaPx || x == Size - 1 - SafeAreaPx || y == Size - 1 - SafeAreaPx)
        {
            return true;
        }

        // Ruler ticks: along the top and left edges, every 10 px, each 10 px long.
        if (y < RulerStepPx && x % RulerStepPx == 0)
        {
            return true;
        }

        return x < RulerStepPx && y % RulerStepPx == 0;
    }

    /// <summary>The document as JSON: the frame once, then the three golden labels, one copy each.</summary>
    public static string ToJson()
    {
        var labels = new List<object> { new { copies = 1, image = Convert.ToBase64String(Frame()) } };
        labels.AddRange(Golden.All.Select(name => new { copies = 1, image = Convert.ToBase64String(Golden.Read(name)) }));

        var document = new
        {
            format = new { widthMm = 25.4, heightMm = 25.4, dpi = 300 },
            labels,
        };
        return JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true });
    }
}
