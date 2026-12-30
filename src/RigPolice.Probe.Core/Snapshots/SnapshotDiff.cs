using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Snapshots;

public sealed record DefaultChange(FirmwareDefault Before, FirmwareDefault After)
{
    internal static DefaultChange? Compare(FirmwareDefault? first, FirmwareDefault? second, BiosSettingKind kind, bool sameBios) =>
        first is not null && second is not null &&
        Differs(first.Value, first.Label, second.Value, second.Label, kind, sameBios)
            ? new DefaultChange(first, second)
            : null;

    internal static bool Differs(decimal first, string? firstLabel, decimal second, string? secondLabel,
        BiosSettingKind kind, bool sameBios)
    {
        if (sameBios)
            return first != second;
        if (firstLabel is not null && secondLabel is not null)
            return !string.Equals(firstLabel, secondLabel, StringComparison.OrdinalIgnoreCase);
        return kind != BiosSettingKind.Choice && firstLabel is null && secondLabel is null && first != second;
    }
}

public sealed record SettingChange(SnapshotSetting Before, SnapshotSetting After)
{
    public MatchConfidence? Confidence { get; init; }

    public bool ConfiguredChanged => DefaultChange.Differs(
        Before.Value, Before.Label, After.Value, After.Label, Before.Kind, Confidence is null);
    public DefaultChange? Default => DefaultChange.Compare(Before.Default, After.Default, Before.Kind, Confidence is null);
    public DefaultChange? ManufacturingDefault => DefaultChange.Compare(
        Before.ManufacturingDefault, After.ManufacturingDefault, Before.Kind, Confidence is null);

    internal bool HasChanges => ConfiguredChanged || Default is not null || ManufacturingDefault is not null;
}

public sealed record IntelRaplComparison(IntelRapl Before, IntelRapl After)
{
    public bool Changed => Before != After;

    internal static IntelRaplComparison? Compare(Snapshot before, Snapshot after) =>
        before.IntelRapl is { } first && after.IntelRapl is { } second &&
        VersionComparison.HaveSameBoard(before.Board, after.Board)
            ? new(first, second) : null;
}

/// <summary>What limits a comparison. Every interface reports all of them in its own words.</summary>
public enum DiffNote
{
    NoSettings,
    DifferentFirmware,
    UncheckedSettings,
    NoSensors,
    DifferentLoad,
    DifferentDuration,
    CrossVersion,
}

public sealed record SensorChange(SensorSummary Before, SensorSummary After);

/// <summary>
/// What differs between two snapshots. It states changes, not effects:
/// two snapshots cannot tell the effect of a setting from noise.
/// </summary>
/// <param name="Settings">Changed settings, or null when they cannot be compared.</param>
/// <param name="Sensors">Sensors whose average changed, or null when a snapshot has none.</param>
/// <param name="MainSensors">The most important of them, with core clocks averaged. Null when a snapshot has no sensors.</param>
/// <param name="Loads">CPU and GPU load, also when unchanged. Null when a snapshot has no sensors.</param>
/// <param name="Pc">Changes in memory, PCI Express and displays, or null when a snapshot lacks any of them.</param>
public sealed record SnapshotDiff(
    IReadOnlyList<SettingChange>? Settings,
    IReadOnlyList<SensorChange>? Sensors,
    IReadOnlyList<SensorChange>? MainSensors,
    IReadOnlyList<SensorChange>? Loads,
    IReadOnlyList<PcChange>? Pc)
{
    // Percentage points. A background task moves the load of an idle PC by more than this.
    private const double SimilarLoad = 5;

    /// <summary>Whether the PC was busier in one snapshot, so that readings differ for that reason alone.</summary>
    public bool HasDifferentLoad =>
        Loads?.Any(l => Math.Abs(l.After.Average - l.Before.Average) > SimilarLoad) == true;

    public IntelRaplComparison? IntelRapl { get; init; }
    public VersionComparison? CrossVersion { get; init; }
    public IReadOnlyList<DiffNote> Notes { get; private init; } = [];

    public static bool HaveSameBios(Snapshot before, Snapshot after) => before.Board == after.Board;

    public static SnapshotDiff Compare(Snapshot before, Snapshot after)
    {
        var diff = CompareFacts(before, after);
        return diff with { Notes = [.. FindNotes(diff, before, after)] };
    }

    private static IEnumerable<DiffNote> FindNotes(SnapshotDiff diff, Snapshot before, Snapshot after)
    {
        if (diff.Settings is null)
            yield return before.Settings is not { Count: > 0 } || after.Settings is not { Count: > 0 }
                ? DiffNote.NoSettings
                : DiffNote.DifferentFirmware;
        else if (before.SettingsVerified is false || after.SettingsVerified is false)
            yield return DiffNote.UncheckedSettings;

        if (diff.Sensors is null)
            yield return DiffNote.NoSensors;
        if (diff.HasDifferentLoad)
            yield return DiffNote.DifferentLoad;
        if (diff.Sensors is not null && before.Seconds != after.Seconds)
            yield return DiffNote.DifferentDuration;
        if (diff.CrossVersion is not null)
            yield return DiffNote.CrossVersion;
    }

    private static SnapshotDiff CompareFacts(Snapshot before, Snapshot after)
    {
        VersionComparison? crossVersion = null;
        IReadOnlyList<SettingChange>? settings = null;
        if (before.Settings is { Count: > 0 } first && after.Settings is { Count: > 0 } second)
        {
            if (HaveSameBios(before, after))
                settings = CompareSettings(first, second);
            else if (VersionComparison.CanCompare(before.Board, after.Board))
            {
                crossVersion = VersionComparison.Compare(first, second);
                settings = crossVersion.Changes;
            }
        }

        var pc = before.Pc is { Memory: not null, Pcie: not null, Displays: not null } &&
            after.Pc is { Memory: not null, Pcie: not null, Displays: not null }
                ? PcDiff.Compare(before.Pc, after.Pc) : null;

        var limits = IntelRaplComparison.Compare(before, after);
        if (before.Sensors is not { } old || after.Sensors is not { } current)
            return new SnapshotDiff(settings, null, null, null, pc) { CrossVersion = crossVersion, IntelRapl = limits };

        return new SnapshotDiff(
            settings,
            OnlyChanged(Pair(old, current)),
            OnlyChanged(Pair(Snapshots.MainSensors.Select(old), Snapshots.MainSensors.Select(current))),
            [.. Pair(Snapshots.MainSensors.SelectLoads(old), Snapshots.MainSensors.SelectLoads(current))],
            pc) { CrossVersion = crossVersion, IntelRapl = limits };
    }

    private static List<SettingChange> CompareSettings(
        IEnumerable<SnapshotSetting> before, IEnumerable<SnapshotSetting> after)
    {
        // Several menus can show the same stored value, so report each place in memory once.
        var old = before.DistinctBy(Location).ToDictionary(Location);

        return
        [
            .. after.DistinctBy(Location)
                .Where(setting => old.ContainsKey(Location(setting)))
                .Select(setting => new SettingChange(old[Location(setting)], setting))
                .Where(change => change.HasChanges)
        ];

        static (string, int) Location(SnapshotSetting setting) => (setting.Variable, setting.Offset);
    }

    private static List<SensorChange> OnlyChanged(IEnumerable<SensorChange> sensors) =>
        [.. sensors.Where(s => s.Before.Average != s.After.Average)];

    private static IEnumerable<SensorChange> Pair(IEnumerable<SensorSummary> before, IEnumerable<SensorSummary> after)
    {
        var old = Number(before).ToDictionary(s => s.Key, s => s.Sensor);

        return Number(after)
            .Where(s => old.ContainsKey(s.Key))
            .Select(s => new SensorChange(old[s.Key], s.Sensor));

        // A device can have sensors with equal names, so tell them apart by their order.
        static IEnumerable<((string, string, string, int) Key, SensorSummary Sensor)> Number(
            IEnumerable<SensorSummary> sensors) =>
            sensors.GroupBy(s => (s.Device, s.Type, s.Name))
                .SelectMany(g => g.Select((s, i) => ((s.Device, s.Type, s.Name, i), s)));
    }
}
