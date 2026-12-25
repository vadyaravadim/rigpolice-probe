using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class SnapshotCommands
{
    // Load, data and similar sensors change all the time and say nothing about settings.
    private static readonly string[] ComparedSensors = ["Voltage", "Current", "Power", "Temperature", "Clock", "Fan"];

    [SupportedOSPlatform("windows")]
    public static int Take(string? imagePath, string output, int seconds, bool allowUnknownVersion)
    {
        // Settings first: a wrong image should fail before the long measurement.
        var settings = imagePath is null ? null : BiosCommands.ReadValues(imagePath, allowUnknownVersion);
        var sensors = SensorCommands.Measure(seconds);

        Save(Snapshot.Create(BoardInfo.Read(), settings, seconds, sensors), output);
        return ExitCode.Success;
    }

    public static void Save(Snapshot snapshot, string path)
    {
        snapshot.Save(path);
        Console.Error.WriteLine($"Saved to {path}");
    }

    public static int Diff(string beforePath, string afterPath)
    {
        var before = Snapshot.Load(beforePath);
        var after = Snapshot.Load(afterPath);
        var diff = SnapshotDiff.Compare(before, after);

        Console.WriteLine("BIOS settings");
        if (diff.Settings is null)
            Console.WriteLine(SnapshotDiff.HaveSameBios(before, after)
                ? "  Not compared: a file has no BIOS settings."
                : "  Not compared: the files are from different boards or BIOS versions.");
        else if (diff.Settings.Count == 0)
            Console.WriteLine("  No changes.");
        else
            foreach (var (old, current) in diff.Settings)
                Console.WriteLine($"  {string.Join(" > ", current.Path.Append(current.Name))}: {Format(old)} -> {Format(current)}");

        Console.WriteLine();
        Console.WriteLine("Sensors, average");
        if (diff.Sensors is null)
        {
            Console.WriteLine("  Not compared: a file has no sensors.");
            return ExitCode.Success;
        }

        foreach (var device in diff.Sensors.Where(c => ComparedSensors.Contains(c.After.Type)).GroupBy(c => c.After.Device))
        {
            Console.WriteLine($"  {device.Key}");
            foreach (var (old, current) in device)
                Console.WriteLine($"    {current.Type,-12} {current.Name,-28} {old.Average,10:0.###} -> {current.Average,10:0.###} "
                    + $"{current.Unit,-4} {current.Average - old.Average,10:+0.###;-0.###;0}");
        }

        Console.WriteLine();
        if (before.Seconds != after.Seconds)
            Console.WriteLine($"Measured for different times: {before.Seconds} s and {after.Seconds} s.");
        Console.WriteLine("Two snapshots show what changed, not why: load, room temperature and noise also move the readings.");
        return ExitCode.Success;
    }

    private static string Format(SnapshotSetting setting) =>
        setting.Label is null ? $"{setting.Value}" : $"{setting.Label} ({setting.Value})";
}
