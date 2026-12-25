using System.Runtime.CompilerServices;
using System.Text.Json;
using RigPolice.Probe.Core.Firmware.Image;
using Xunit.Abstractions;

namespace RigPolice.Probe.Core.Tests;

/// <summary>Checks real vendor images. Download them first with tools/Get-BiosImages.ps1.</summary>
public class BiosImageTests(ITestOutputHelper output)
{
    private sealed record ExpectedImage(
        string Board, string File, string BiosVersion, string BiosDate, bool VersionInImage, int Settings, Sample Sample);

    private sealed record Sample(string Name, string Variable, int Offset);

    [Fact]
    public void Reads_vendor_images()
    {
        var tests = Path.GetDirectoryName(ThisFile())!;
        var images = Path.Combine(tests, "..", "..", "firmware", "images");
        var expected = JsonSerializer.Deserialize<ExpectedImage[]>(
            File.ReadAllText(Path.Combine(tests, "bios-images.json")), JsonSerializerOptions.Web)!;

        Assert.Multiple([.. expected.Select(image => (Action)(() => Check(image, Path.Combine(images, image.File))))]);
    }

    private void Check(ExpectedImage expected, string path)
    {
        if (!File.Exists(path))
        {
            output.WriteLine($"Skipped, not downloaded: {expected.Board}");
            return;
        }

        var image = FirmwareImage.Parse(File.ReadAllBytes(path));
        var settings = image.ReadSettings();
        output.WriteLine($"{expected.Board}: {settings.Count} settings");

        Assert.Equal(
            expected.VersionInImage ? ImageMatch.Exact : ImageMatch.DateOnly,
            image.Compare(expected.BiosVersion, expected.BiosDate));
        Assert.True(expected.Settings == settings.Count,
            $"{expected.Board}: expected {expected.Settings} settings, found {settings.Count}.");
        Assert.Contains(settings, s => s.Name == expected.Sample.Name
            && s.Location.Variable == expected.Sample.Variable && s.Location.Offset == expected.Sample.Offset);
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
