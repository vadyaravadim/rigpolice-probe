using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal sealed class SnapshotDiffPrinter(
    Snapshot before, Snapshot after, SnapshotDiff diff, TextWriter output)
{
    // Load is shown on its own. Data and similar sensors change all the time and say nothing about settings.
    private static readonly string[] ComparedSensors = ["Voltage", "Current", "Power", "Temperature", "Clock", "Fan"];

    public void PrintSettings(string beforePath, string afterPath)
    {
        output.WriteLine("BIOS settings");
        if (diff.CrossVersion is { } versions)
        {
            output.WriteLine($"  {before.Board.Model}, cross-version: {before.Board.BiosVersion} -> {after.Board.BiosVersion}");
            output.WriteLine($"  Before: {beforePath}");
            output.WriteLine($"  After:  {afterPath}");
            output.WriteLine($"  Heuristic matches: {versions.High} High, {versions.Medium} Medium.");
        }
        PrintNotes(DiffNote.CrossVersion, DiffNote.NoSettings, DiffNote.DifferentFirmware);

        if (diff.Settings is { Count: 0 })
            output.WriteLine(diff.CrossVersion is null ? "  No changes." : "  No changes among matched settings.");
        foreach (var change in diff.Settings ?? [])
            PrintSetting(change);

        if (diff.CrossVersion is { } report)
        {
            PrintUnresolved("Uncertain", report.Uncertain);
            PrintUnresolved("Unmatched", report.Unmatched);
        }
    }

    public void PrintPowerLimits()
    {
        if (diff.IntelRapl is not var (first, second))
            return;

        output.WriteLine();
        output.WriteLine("Intel RAPL, programmed package limits (effective limits unknown)");
        output.WriteLine($"  PL1: {Power(first.Pl1Watts, first.Pl1Enabled)} -> {Power(second.Pl1Watts, second.Pl1Enabled)}");
        output.WriteLine($"  PL2: {Power(first.Pl2Watts, first.Pl2Enabled)} -> {Power(second.Pl2Watts, second.Pl2Enabled)}");
        output.WriteLine($"  Tau (PL1): {first.TauSeconds} -> {second.TauSeconds} s");

        static string Power(double watts, bool enabled) => $"{watts} W ({(enabled ? "enabled" : "disabled")})";
    }

    public void PrintHardware()
    {
        if (diff.Pc is null)
            return;

        output.WriteLine();
        output.WriteLine("Memory, PCI Express, displays");
        if (diff.Pc.Count == 0)
            output.WriteLine("  No changes.");
        foreach (var change in diff.Pc)
            output.WriteLine($"  {change.Name}: {change.Before ?? "absent"} -> {change.After ?? "absent"}");
    }

    public void PrintSensors(bool showAll)
    {
        output.WriteLine();
        if (diff is not { Sensors: { } all, MainSensors: { } main, Loads: { } loads })
        {
            output.WriteLine("Sensors");
            PrintNotes(DiffNote.NoSensors);
            return;
        }

        output.WriteLine("Load, average");
        PrintReadings(loads);
        PrintNotes(DiffNote.DifferentLoad, DiffNote.DifferentDuration);

        var compared = all.Where(c => ComparedSensors.Contains(c.After.Type)).ToList();
        output.WriteLine();
        output.WriteLine(showAll ? "All sensors, average" : "Main sensors, average");
        PrintReadings(showAll ? compared : main);
        if (!showAll)
            output.WriteLine($"  Add --all to see every changed sensor ({compared.Count}).");

        output.WriteLine();
        output.WriteLine("Two snapshots show what changed, not why: load, room temperature and noise also move the readings.");
    }

    public static void PrintDefaults(TextWriter output, DefaultChange? standard, DefaultChange? manufacturing)
    {
        if (standard is not null)
            output.WriteLine($"    Default: {Format(standard.Before)} -> {Format(standard.After)}");
        if (manufacturing is not null)
            output.WriteLine($"    Manufacturing default: {Format(manufacturing.Before)} -> {Format(manufacturing.After)}");
    }

    internal static string Describe(DiffNote note, Snapshot before, Snapshot after) => note switch
    {
        DiffNote.NoSettings => "Not compared: a file has no BIOS settings.",
        DiffNote.DifferentFirmware => "Not compared: board or firmware identity differs or is incomplete.",
        DiffNote.UncheckedSettings => $"Warning: {ReportContent.UncheckedSettings}",
        DiffNote.NoSensors => "Not compared: a file has no sensors.",
        DiffNote.DifferentLoad => "Warning: the load was different, and that alone changes the readings below.",
        DiffNote.DifferentDuration => $"Warning: measured for different times, {before.Seconds} s and {after.Seconds} s.",
        DiffNote.CrossVersion => "Defaults are compared only when known on both sides. Auto does not tell us what the BIOS applied.",
        _ => throw new ArgumentOutOfRangeException(nameof(note)),
    };

    private void PrintNotes(params DiffNote[] notes)
    {
        foreach (var note in notes.Where(diff.Notes.Contains))
            output.WriteLine($"  {Describe(note, before, after)}");
    }

    private void PrintSetting(SettingChange change)
    {
        var confidence = change.Confidence is null ? "" : $"[{change.Confidence}] ";
        var name = string.Join(" > ", change.After.Path.Append(change.After.Name));
        var configured = $"{Format(change.Before)} -> {Format(change.After)}";
        if (change.Default is null && change.ManufacturingDefault is null)
            output.WriteLine($"  {confidence}{name}: {configured}");
        else
        {
            output.WriteLine($"  {confidence}{name}");
            output.WriteLine($"    Configured: {configured}");
            PrintDefaults(output, change.Default, change.ManufacturingDefault);
        }
        if (MainSensors.RelatedMeasurement(change, before, after) is { } pair)
            output.WriteLine($"    Related average ({pair.After.Device}, {pair.After.Name}): "
                + $"{pair.Before.Average:0.###} -> {pair.After.Average:0.###} {pair.After.Unit}");
    }

    private void PrintReadings(IReadOnlyCollection<SensorChange> sensors)
    {
        if (sensors.Count == 0)
            output.WriteLine("  No changes.");

        foreach (var device in sensors.GroupBy(c => c.After.Device))
        {
            output.WriteLine($"  {device.Key}");
            foreach (var (old, current) in device)
                output.WriteLine($"    {current.Type,-12} {current.Name,-28} {old.Average,10:0.###} -> {current.Average,10:0.###} "
                    + $"{current.Unit,-4} {current.Average - old.Average,10:+0.###;-0.###;0}");
        }
    }

    private void PrintUnresolved(string title, IReadOnlyList<UnresolvedSetting> entries)
    {
        output.WriteLine($"  {title} entries: {entries.Count}");
        foreach (var (setting, isBefore) in entries)
            output.WriteLine($"    {(isBefore ? "Before" : "After")}: {string.Join(" > ", setting.Path.Append(setting.Name))}: {Format(setting)}");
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
