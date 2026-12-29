using System.Runtime.Versioning;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class SnapshotCommands
{
    // Load is shown on its own. Data and similar sensors change all the time and say nothing about settings.
    private static readonly string[] ComparedSensors = ["Voltage", "Current", "Power", "Temperature", "Clock", "Fan"];

    [SupportedOSPlatform("windows")]
    public static string? FindImage(bool allowUnknownVersion)
    {
        if (!WindowsFirmware.IsUefiBoot())
        {
            Console.Error.WriteLine("No BIOS settings: Windows is booted in legacy mode.");
            return null;
        }

        var board = BoardInfo.Read();
        if (IsInteractive)
            return BiosSetup.Create(allowUnknownVersion, Console.Error).Ensure(board);

        var found = new BiosFolder(ProbeHome.Bios, allowUnknownVersion).Find(board);
        Console.Error.WriteLine(found.Path is null ? found.Note : $"BIOS image: {found.Path}");
        return found.Path;
    }

    public static bool IsInteractive =>
        CanAsk(Console.IsInputRedirected || Console.IsErrorRedirected, Environment.IsPrivilegedProcess);

    internal static bool CanAsk(bool isRedirected, bool isAdministrator) => !isRedirected && isAdministrator;

    [SupportedOSPlatform("windows")]
    public static Snapshot Take(
        string? imagePath, int seconds, bool allowUnknownVersion, Action<int>? onSecond = null,
        CancellationToken cancellationToken = default)
    {
        // Settings first: a wrong image should fail before the long measurement.
        var settings = imagePath is null ? null : BiosCommands.ReadValues(imagePath, allowUnknownVersion);
        var sensors = SensorCommands.Measure(seconds, onSecond, cancellationToken);

        return Snapshot.Create(BoardInfo.Read(), settings, seconds, sensors, PcInfo.Read()) with
        {
            IntelRapl = IntelRapl.Read(),
        };
    }

    [SupportedOSPlatform("windows")]
    public static int Send(string pipe, string? imagePath, int seconds, bool allowUnknownVersion) =>
        ElevatedSnapshot.Send(pipe, onSecond => Take(imagePath, seconds, allowUnknownVersion, onSecond));

    public static void Save(Snapshot snapshot, string path, FileMode mode = FileMode.Create)
    {
        snapshot.Save(path, mode);
        Console.Error.WriteLine($"Saved to {path}");
    }

    [SupportedOSPlatform("windows")]
    public static void TakeAndSave(string? imagePath, int seconds, bool allowUnknownVersion, string path) =>
        SaveNew(() => Take(imagePath, seconds, allowUnknownVersion), path);

    internal static void SaveNew(Func<Snapshot> take, string path, string lockName = Measurement.LockName)
    {
        using var measurement = Measurement.Start(lockName);
        Save(take(), path, FileMode.CreateNew);
    }

    public static int Diff(string beforePath, string afterPath, bool showAll, TextWriter errors)
    {
        var before = Snapshot.Load(beforePath);
        var after = Snapshot.Load(afterPath);
        var diff = SnapshotDiff.Compare(before, after);

        foreach (var warning in before.Warnings ?? [])
            errors.WriteLine($"Warning: {beforePath}: {warning}");
        foreach (var warning in after.Warnings ?? [])
            errors.WriteLine($"Warning: {afterPath}: {warning}");
        if (HasUncheckedSettings(diff, before, after))
            errors.WriteLine($"Warning: {HtmlReport.UncheckedSettings}");

        Console.WriteLine("BIOS settings");
        if (diff.CrossVersion is { } versions)
        {
            Console.WriteLine($"  {before.Board.Model}, cross-version: {before.Board.BiosVersion} -> {after.Board.BiosVersion}");
            Console.WriteLine($"  Before: {beforePath}");
            Console.WriteLine($"  After:  {afterPath}");
            Console.WriteLine($"  Heuristic matches: {versions.High} High, {versions.Medium} Medium.");
            Console.WriteLine("  Defaults are compared only when known on both sides. Auto does not tell us what the BIOS applied.");
        }
        if (diff.Settings is null)
            Console.WriteLine(before.Settings is not { Count: > 0 } || after.Settings is not { Count: > 0 }
                ? "  Not compared: a file has no BIOS settings."
                : "  Not compared: board or firmware identity differs or is incomplete.");
        else if (diff.Settings.Count == 0)
            Console.WriteLine(diff.CrossVersion is null ? "  No changes." : "  No changes among matched settings.");
        else
            foreach (var change in diff.Settings)
            {
                var confidence = change.Confidence is null ? "" : $"[{change.Confidence}] ";
                var current = change.After;
                var name = string.Join(" > ", current.Path.Append(current.Name));
                var configured = $"{Format(change.Before)} -> {Format(current)}";
                if (change.Default is null && change.ManufacturingDefault is null)
                    Console.WriteLine($"  {confidence}{name}: {configured}");
                else
                {
                    Console.WriteLine($"  {confidence}{name}");
                    Console.WriteLine($"    Configured: {configured}");
                    PrintDefaults(Console.Out, change.Default, change.ManufacturingDefault);
                }
                if (MainSensors.RelatedMeasurement(change, before, after) is { } pair)
                    Console.WriteLine($"    Related average ({pair.After.Device}, {pair.After.Name}): "
                        + $"{pair.Before.Average:0.###} -> {pair.After.Average:0.###} {pair.After.Unit}");
            }

        if (diff.CrossVersion is { } report)
        {
            PrintUnresolved("Uncertain", report.Uncertain);
            PrintUnresolved("Unmatched", report.Unmatched);
        }

        if (diff.IntelRapl is { } limits)
        {
            Console.WriteLine();
            Console.WriteLine("Intel RAPL, programmed package limits (effective limits unknown)");
            var (first, second) = limits;
            Console.WriteLine($"  PL1: {Power(first.Pl1Watts, first.Pl1Enabled)} -> {Power(second.Pl1Watts, second.Pl1Enabled)}");
            Console.WriteLine($"  PL2: {Power(first.Pl2Watts, first.Pl2Enabled)} -> {Power(second.Pl2Watts, second.Pl2Enabled)}");
            Console.WriteLine($"  Tau (PL1): {first.TauSeconds} -> {second.TauSeconds} s");

            static string Power(double watts, bool enabled) => $"{watts} W ({(enabled ? "enabled" : "disabled")})";
        }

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
        PrintStarRequest(Console.Out, Console.IsOutputRedirected);
        return ExitCode.Success;
    }

    internal static bool HasUncheckedSettings(SnapshotDiff diff, Snapshot before, Snapshot after) =>
        diff.Settings is not null && (before.SettingsVerified is false || after.SettingsVerified is false);

    internal static void PrintStarRequest(TextWriter output, bool isRedirected)
    {
        if (isRedirected)
            return;

        output.WriteLine();
        output.WriteLine("Useful? A star on GitHub helps others find it: https://github.com/vadyaravadim/rigpolice-probe");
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

    private static void PrintUnresolved(string title, IReadOnlyList<UnresolvedSetting> entries)
    {
        Console.WriteLine($"  {title} entries: {entries.Count}");
        foreach (var (setting, isBefore) in entries)
            Console.WriteLine($"    {(isBefore ? "Before" : "After")}: {string.Join(" > ", setting.Path.Append(setting.Name))}: {Format(setting)}");
    }

    internal static void PrintDefaults(TextWriter output, DefaultChange? standard, DefaultChange? manufacturing)
    {
        if (standard is not null)
            output.WriteLine($"    Default: {Format(standard.Before)} -> {Format(standard.After)}");
        if (manufacturing is not null)
            output.WriteLine($"    Manufacturing default: {Format(manufacturing.Before)} -> {Format(manufacturing.After)}");
    }

    private static string Format(FirmwareDefault value) =>
        value.Label is null ? $"{value.Value}" : $"{value.Label} ({value.Value})";

    private static string Format(SnapshotSetting setting)
    {
        if (setting.Label is not null)
            return $"{setting.Label} ({setting.Value})";
        return ConfiguredValue.From(setting) is { } value ? $"{setting.Value} ({value.Display})" : $"{setting.Value}";
    }
}
