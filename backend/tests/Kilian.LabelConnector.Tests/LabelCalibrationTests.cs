using System.Text.Json;
using Kilian.LabelConnector.Tests;

namespace Kilian.LabelConnector;

public sealed class LabelCalibrationTests
{
    /// <summary>Writes <c>artifacts/labels/calibration.json</c> at the repository root for the printer spike.</summary>
    [Fact]
    public void LabelCalibration_writes_the_calibration_document()
    {
        var path = Path.Combine(RepositoryRoot(), "artifacts", "labels", "calibration.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, LabelCalibration.ToJson());

        var document = JsonSerializer.Deserialize<LabelJobDocument>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(document);
        Assert.Equal(300, document.Format!.Dpi);
        Assert.Equal(4, document.Labels.Count);
        Assert.All(document.Labels, label => Assert.Equal(1, label.Copies));
        Assert.All(document.Labels, label => Assert.Equal(Golden.Read(Golden.Ean13).Length, label.Image.Length));
    }

    /// <summary>The directory that holds <c>backend/</c>, found by walking up from the test binary.</summary>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "backend", "Kilian.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found above the test binary.");
    }
}
