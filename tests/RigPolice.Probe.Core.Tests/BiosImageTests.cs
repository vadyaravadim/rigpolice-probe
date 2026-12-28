using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;
using RigPolice.Probe.Core.Snapshots;
using Xunit.Abstractions;

namespace RigPolice.Probe.Core.Tests;

/// <summary>Checks real vendor images. Download them first with tools/Get-BiosImages.ps1.</summary>
public class BiosImageTests(ITestOutputHelper output)
{
    private sealed record ExpectedImage(
        string Board, string File, string BiosVersion, string BiosDate, bool VersionInImage, int Settings,
        int StandardDefaults, int ManufacturingDefaults, Sample[] Samples, ExpectedChanges? ChangesSince);

    private sealed record Sample(
        string Name, string[] Path, string Variable, int Offset, int Size, decimal? Default, string[] Options);

    private sealed record ExpectedChanges(string File, int StandardCompared, int ManufacturingCompared, int Uncertain,
        int Added, int Removed, int Renamed, int ChangedOptions, string[] Defaults);

    [Fact]
    public void Reads_vendor_images() =>
        Assert.Multiple([.. ExpectedImages().Select(image => (Action)(() => Check(image, ImagePath(image.File))))]);

    [Fact]
    public void Compares_vendor_images_of_neighboring_versions() =>
        Assert.Multiple([.. ExpectedImages().Where(image => image.ChangesSince is not null)
            .Select(image => (Action)(() => CheckChanges(image, image.ChangesSince!)))]);

    private void CheckChanges(ExpectedImage image, ExpectedChanges expected)
    {
        var (before, after) = (ImagePath(expected.File), ImagePath(image.File));
        if (!File.Exists(before) || !File.Exists(after))
        {
            output.WriteLine($"Skipped, not downloaded: {image.Board}, {expected.File} and {image.File}");
            return;
        }

        var diff = FirmwareImageDiff.Compare(
            FirmwareImage.Parse(File.ReadAllBytes(before)), FirmwareImage.Parse(File.ReadAllBytes(after)));

        Assert.Equal(expected.Defaults, diff.Changes.Select(c => $"{c.Name}: {Text(c.Default?.Before)} -> {Text(c.Default?.After)}"));
        Assert.Equal(
            (expected.StandardCompared, expected.ManufacturingCompared, expected.Uncertain),
            (diff.StandardCompared, diff.ManufacturingCompared, diff.Uncertain));
        Assert.Equal(
            (expected.Added, expected.Removed, expected.Renamed, expected.ChangedOptions),
            (diff.Menu.Added.Count, diff.Menu.Removed.Count, diff.Menu.Renamed.Count, diff.Menu.ChangedOptions.Count));
    }

    private static string? Text(FirmwareDefault? value) => value?.Label ?? value?.Value.ToString(CultureInfo.InvariantCulture);

    private void Check(ExpectedImage expected, string path)
    {
        if (!File.Exists(path))
        {
            output.WriteLine($"Skipped, not downloaded: {expected.Board}");
            return;
        }

        var image = FirmwareImage.Parse(File.ReadAllBytes(path));
        var board = image.ReadBoard();
        Assert.Equal(expected.BiosDate, board.BiosDate);
        if (expected.VersionInImage)
            Assert.Equal(expected.BiosVersion, board.BiosVersion);
        Assert.Contains(expected.Board.Split(' ')[1], board.Model);
        var settings = image.ReadSettings();
        var standard = settings.Count(s => s.DefaultValue.HasValue);
        var manufacturing = settings.Count(s => s.ManufacturingDefaultValue.HasValue);
        output.WriteLine($"{expected.Board}: {settings.Count} settings, {standard} standard, {manufacturing} manufacturing defaults");

        Assert.Equal(
            expected.VersionInImage ? ImageMatch.Exact : ImageMatch.DateOnly,
            image.Compare(board with { BiosVersion = expected.BiosVersion, BiosDate = expected.BiosDate }));
        Assert.DoesNotContain(settings, s => s.Name.Contains('\e') || s.Options.Any(o => o.Label.Contains('\e')));
        Assert.True(expected.Settings == settings.Count,
            $"{expected.Board}: expected {expected.Settings} settings, found {settings.Count}.");
        Assert.Equal((expected.StandardDefaults, expected.ManufacturingDefaults), (standard, manufacturing));
        Assert.All(expected.Samples, sample => Assert.Contains(settings, s => s.Name == sample.Name
            && s.Path.SequenceEqual(sample.Path)
            && (s.Location.Variable, s.Location.Offset, s.Location.Size) == (sample.Variable, sample.Offset, sample.Size)
            && s.DefaultValue == sample.Default
            && s.Options.Select(o => $"{o.Label}={o.Value}").SequenceEqual(sample.Options)));
    }

    private static ExpectedImage[] ExpectedImages() => JsonSerializer.Deserialize<ExpectedImage[]>(
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(ThisFile())!, "bios-images.json")), JsonSerializerOptions.Web)!;

    private static string ImagePath(string file) =>
        Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "firmware", "images", file);

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
