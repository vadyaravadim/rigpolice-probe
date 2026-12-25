using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Snapshots;

public sealed record SettingChange(SnapshotSetting Before, SnapshotSetting After);

public sealed record SensorChange(SensorSummary Before, SensorSummary After);

/// <summary>
/// What differs between two snapshots. It states changes, not effects:
/// two snapshots cannot tell the effect of a setting from noise.
/// </summary>
/// <param name="Settings">Changed settings, or null when they cannot be compared.</param>
/// <param name="Sensors">Sensors whose average changed, or null when a snapshot has none.</param>
/// <param name="MainSensors">The most important of them, with core clocks averaged. Null when a snapshot has no sensors.</param>
/// <param name="Loads">CPU and GPU load, also when unchanged. Null when a snapshot has no sensors.</param>
/// <param name="Pc">Changes in memory, PCI Express and displays, or null when a snapshot has none of them.</param>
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

    /// <summary>Settings move between BIOS versions, so they are compared only within one version of one board.</summary>
    public static bool HaveSameBios(Snapshot before, Snapshot after) => before.Board == after.Board;

    public static SnapshotDiff Compare(Snapshot before, Snapshot after)
    {
        var settings = HaveSameBios(before, after) && before.Settings is { Count: > 0 } && after.Settings is { Count: > 0 }
            ? CompareSettings(before.Settings, after.Settings)
            : null;

        var pc = before.Pc is not null && after.Pc is not null ? PcDiff.Compare(before.Pc, after.Pc) : null;

        if (before.Sensors is not { } old || after.Sensors is not { } current)
            return new SnapshotDiff(settings, null, null, null, pc);

        return new SnapshotDiff(
            settings,
            OnlyChanged(Pair(old, current)),
            OnlyChanged(Pair(Snapshots.MainSensors.Select(old), Snapshots.MainSensors.Select(current))),
            [.. Pair(Snapshots.MainSensors.SelectLoads(old), Snapshots.MainSensors.SelectLoads(current))],
            pc);
    }

    private static List<SettingChange> CompareSettings(
        IEnumerable<SnapshotSetting> before, IEnumerable<SnapshotSetting> after)
    {
        // Several menus can show the same stored value, so report each place in memory once.
        var old = before.DistinctBy(Location).ToDictionary(Location);

        return
        [
            .. after.DistinctBy(Location)
                .Where(setting => old.TryGetValue(Location(setting), out var previous) && previous.Value != setting.Value)
                .Select(setting => new SettingChange(old[Location(setting)], setting))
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
