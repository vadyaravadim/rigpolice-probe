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
public sealed record SnapshotDiff(IReadOnlyList<SettingChange>? Settings, IReadOnlyList<SensorChange>? Sensors)
{
    /// <summary>Settings move between BIOS versions, so they are compared only within one version of one board.</summary>
    public static bool HaveSameBios(Snapshot before, Snapshot after) => before.Board == after.Board;

    public static SnapshotDiff Compare(Snapshot before, Snapshot after) => new(
        HaveSameBios(before, after) && before.Settings is not null && after.Settings is not null
            ? CompareSettings(before.Settings, after.Settings)
            : null,
        before.Sensors is not null && after.Sensors is not null
            ? CompareSensors(before.Sensors, after.Sensors)
            : null);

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

    private static List<SensorChange> CompareSensors(IEnumerable<SensorSummary> before, IEnumerable<SensorSummary> after)
    {
        var old = Number(before).ToDictionary(s => s.Key, s => s.Sensor);

        return
        [
            .. Number(after)
                .Where(s => old.TryGetValue(s.Key, out var previous) && previous.Average != s.Sensor.Average)
                .Select(s => new SensorChange(old[s.Key], s.Sensor))
        ];

        // A device can have sensors with equal names, so tell them apart by their order.
        static IEnumerable<((string, string, string, int) Key, SensorSummary Sensor)> Number(
            IEnumerable<SensorSummary> sensors) =>
            sensors.GroupBy(s => (s.Device, s.Type, s.Name))
                .SelectMany(g => g.Select((s, i) => ((s.Device, s.Type, s.Name, i), s)));
    }
}
