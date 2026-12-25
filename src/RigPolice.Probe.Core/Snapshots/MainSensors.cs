using System.Text.RegularExpressions;
using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Snapshots;

/// <summary>Picks the few readings that people compare first. Names are those LibreHardwareMonitor uses.</summary>
internal static partial class MainSensors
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
