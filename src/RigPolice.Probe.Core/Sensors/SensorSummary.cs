using System.Text.Json.Serialization;

namespace RigPolice.Probe.Core.Sensors;

/// <summary>One sensor over the measured time.</summary>
/// <param name="Device">For example the CPU model or the board's monitoring chip.</param>
/// <param name="Type">For example Voltage or Temperature.</param>
public sealed record SensorSummary(
    string Device, string Type, string Name, string Unit, [property: JsonRequired] double Min, [property: JsonRequired] double Average,
    [property: JsonRequired] double Max);

/// <summary>Collects samples of many sensors and summarizes them.</summary>
internal sealed class SensorSamples
{
    // Fixed properties of a part, which LibreHardwareMonitor lists together with real readings.
    private static readonly string[] Constants =
        ["Limit", "Resolution", "Warning Temperature", "Critical Temperature", "Distance to TjMax"];

    private readonly record struct Key(string Id, string Device, string Type, string Name, string Unit);

    private readonly Dictionary<Key, List<double>> _samples = [];

    /// <param name="id">Unique, because a device can have several sensors with the same name.</param>
    public void Add(string id, string device, string type, string name, string unit, double? value)
    {
        if (value is not { } number || !double.IsFinite(number)
            || type == "Timing" || Constants.Any(c => name.Contains(c, StringComparison.Ordinal)))
            return;

        var key = new Key(id, device, type, name, unit);
        if (!_samples.TryGetValue(key, out var values))
            _samples[key] = values = [];
        values.Add(number);
    }

    public IReadOnlyList<SensorSummary> Summarize() => CpuSensors.DropFalseReadings(
    [
        // A device that does not report its temperature or power shows zero.
        .. _samples.Where(s => s.Key.Type is not ("Temperature" or "Power") || s.Value.Any(v => v != 0))
            .Select(s => new SensorSummary(
            s.Key.Device, s.Key.Type, s.Key.Name, s.Key.Unit,
            Round(s.Value.Min()), Round(s.Value.Average()), Round(s.Value.Max())))
    ]);

    private static double Round(double value) => Math.Round(value, 3);
}
