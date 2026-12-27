using System.Text.RegularExpressions;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Snapshots;

/// <summary>Picks the few readings that people compare first. Names are those LibreHardwareMonitor uses.</summary>
public static partial class MainSensors
{
    private static readonly HashSet<(string Type, string Name)> Names =
    [
        ("Voltage", "Vcore"), ("Voltage", "Core (SVI2 TFN)"),
        ("Voltage", "GPU Core"), ("Voltage", "GPU Core Voltage"),
        ("Power", "CPU Package"), ("Power", "Package"), ("Power", "GPU Package"), ("Power", "GPU Power"),
        ("Temperature", "CPU Package"), ("Temperature", "Core (Tctl)"), ("Temperature", "Core (Tctl/Tdie)"),
        ("Temperature", "VRM MOS"), ("Temperature", "VRM"),
        ("Temperature", "GPU Core"), ("Temperature", "GPU Hot Spot"),
        ("Clock", "GPU Core"),
    ];

    private static readonly HashSet<string> LoadNames = ["CPU Total", "GPU Core"];

    public static IEnumerable<SensorSummary> Select(IReadOnlyList<SensorSummary> sensors) =>
        sensors.Where(s => Names.Contains((s.Type, s.Name))).Concat(AverageCoreClocks(sensors));

    public static IEnumerable<SensorSummary> SelectLoads(IEnumerable<SensorSummary> sensors) =>
        sensors.Where(s => s.Type == "Load" && LoadNames.Contains(s.Name));

    public static SensorSummary? RelatedMeasurement(SnapshotSetting setting, Snapshot snapshot)
    {
        if (setting.Kind != BiosSettingKind.Number || snapshot.Sensors is not { Count: > 0 } sensors)
            return null;

        var voltage = setting.Name.Equals("CPU Core Voltage", StringComparison.OrdinalIgnoreCase) ||
            setting.Name.Equals("CPU Vcore", StringComparison.OrdinalIgnoreCase);
        if (!voltage && !IsCpuPowerLimit(setting))
            return null;

        var loads = SelectLoads(sensors).Where(s => s.Name == "CPU Total" && s.Unit == "%").Take(2).ToList();
        if (loads is not [var load] || string.IsNullOrWhiteSpace(load.Device))
            return null;

        var readings = sensors.Where(s => s.Device == load.Device && (voltage
            ? s is { Type: "Voltage", Name: "Core (SVI2 TFN)", Unit: "V" }
            : s is { Type: "Power", Name: "CPU Package" or "Package", Unit: "W" })).Take(2).ToList();

        return readings is [var reading] && IsValidReading(reading) ? reading : null;
    }

    public static SensorChange? RelatedMeasurement(SettingChange change, Snapshot before, Snapshot after)
    {
        var old = RelatedMeasurement(change.Before, before);
        var current = RelatedMeasurement(change.After, after);
        return old is not null && current is not null &&
            (old.Device, old.Type, old.Name, old.Unit) == (current.Device, current.Type, current.Name, current.Unit)
            ? new SensorChange(old, current) : null;
    }

    private static bool IsCpuPowerLimit(SnapshotSetting setting)
    {
        if (!PowerLimit().IsMatch(setting.Name))
            return false;

        return setting.Path.Any(p => CpuContext().IsMatch(p)) || CpuContext().IsMatch(setting.Help ?? "");
    }

    [GeneratedRegex(@"\b(?:CPU|Precision Boost Overdrive)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CpuContext();

    private static bool IsValidReading(SensorSummary reading)
    {
        return double.IsFinite(reading.Max) && reading.Max > 0 && reading.Min >= 0 &&
            reading.Min <= reading.Average && reading.Average <= reading.Max;
    }

    [GeneratedRegex(@"\A(?:Power Limit [12]|(?:Long|Short) Duration Power Limit|Package Power Limit ?[12](?: - TDP)?|PPT Limit)(?: ?(?:\((?:W|Watts)\)|\[m?W\]))?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PowerLimit();

    /// <summary>One line for each kind of core, for example "P-Core, all" instead of "P-Core #1" to "P-Core #8".</summary>
    private static IEnumerable<SensorSummary> AverageCoreClocks(IEnumerable<SensorSummary> sensors) =>
        from sensor in sensors
        where sensor.Type == "Clock"
        let match = NumberedCore().Match(sensor.Name)
        where match.Success
        group sensor by (sensor.Device, Kind: match.Groups[1].Value, sensor.Unit) into cores
        select new SensorSummary(
            cores.Key.Device, "Clock", $"{cores.Key.Kind}, all", cores.Key.Unit,
            cores.Min(c => c.Min), Math.Round(cores.Average(c => c.Average), 3), cores.Max(c => c.Max));

    [GeneratedRegex(@"^((?:CPU |[PE]-)?Core) #\d+$")]
    private static partial Regex NumberedCore();
}
