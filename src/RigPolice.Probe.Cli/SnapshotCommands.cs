using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class SnapshotCommands
{
    // Load is shown on its own. Data and similar sensors change all the time and say nothing about settings.
    private static readonly string[] ComparedSensors = ["Voltage", "Current", "Power", "Temperature", "Clock", "Fan"];

    [SupportedOSPlatform("windows")]
    public static Snapshot Take(
        string? imagePath, int seconds, bool allowUnknownVersion, Action<int>? onSecond = null,
        CancellationToken cancellationToken = default)
    {
        // Settings first: a wrong image should fail before the long measurement.
        var settings = imagePath is null ? null : BiosCommands.ReadValues(imagePath, allowUnknownVersion);
        var sensors = SensorCommands.Measure(seconds, onSecond, cancellationToken);

        return Snapshot.Create(BoardInfo.Read(), settings, seconds, sensors, PcInfo.Read());
    }

    [SupportedOSPlatform("windows")]
    public static int Send(string pipe, string? imagePath, int seconds, bool allowUnknownVersion) =>
        ElevatedSnapshot.Send(pipe, onSecond => Take(imagePath, seconds, allowUnknownVersion, onSecond));

    public static void Save(Snapshot snapshot, string path)
    {
        snapshot.Save(path);
        Console.Error.WriteLine($"Saved to {path}");
    }

    public static int Diff(string beforePath, string afterPath, bool showAll)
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

        if (diff.Pc is not null)
        {
            Console.WriteLine();
            Console.WriteLine("Memory, PCI Express, displays");
            if (diff.Pc.Count == 0)
                Console.WriteLine("  No changes.");
            foreach (var change in diff.Pc)
                Console.WriteLine($"  {change.Name}: {change.Before ?? "absent"} -> {change.After ?? "absent"}");
        }

        Console.WriteLine();
        if (diff is not { Sensors: { } all, MainSensors: { } main, Loads: { } loads })
        {
            Console.WriteLine("Sensors");
            Console.WriteLine("  Not compared: a file has no sensors.");
            return ExitCode.Success;
        }

        Console.WriteLine("Load, average");
        PrintSensors(loads);
        if (diff.HasDifferentLoad)
            Console.WriteLine("  Warning: the load was different, and that alone changes the readings below.");
        if (before.Seconds != after.Seconds)
            Console.WriteLine($"  Warning: measured for different times, {before.Seconds} s and {after.Seconds} s.");

        var compared = all.Where(c => ComparedSensors.Contains(c.After.Type)).ToList();
        Console.WriteLine();
        Console.WriteLine(showAll ? "All sensors, average" : "Main sensors, average");
        PrintSensors(showAll ? compared : main);
        if (!showAll)
            Console.WriteLine($"  Add --all to see every changed sensor ({compared.Count}).");

        Console.WriteLine();
        Console.WriteLine("Two snapshots show what changed, not why: load, room temperature and noise also move the readings.");
        return ExitCode.Success;
    }

    private static void PrintSensors(IReadOnlyCollection<SensorChange> sensors)
    {
        if (sensors.Count == 0)
            Console.WriteLine("  No changes.");

        foreach (var device in sensors.GroupBy(c => c.After.Device))
        {
            Console.WriteLine($"  {device.Key}");
            foreach (var (old, current) in device)
                Console.WriteLine($"    {current.Type,-12} {current.Name,-28} {old.Average,10:0.###} -> {current.Average,10:0.###} "
                    + $"{current.Unit,-4} {current.Average - old.Average,10:+0.###;-0.###;0}");
        }
    }

    private static string Format(SnapshotSetting setting) =>
        setting.Label is null ? $"{setting.Value}" : $"{setting.Label} ({setting.Value})";
}
