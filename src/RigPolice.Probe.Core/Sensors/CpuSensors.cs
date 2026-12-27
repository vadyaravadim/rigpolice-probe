namespace RigPolice.Probe.Core.Sensors;

public static class CpuSensors
{
    private const double VoltageDecodedFromZero = 1.55;

    public static bool WereRead(IReadOnlyList<SensorSummary> sensors)
    {
        var cpus = FindDevices(sensors);
        return sensors.Any(s => cpus.Contains(s.Device)
            && s.Type is "Temperature" or "Power" or "Voltage" && s.Max is > 0 and not VoltageDecodedFromZero);
    }

    internal static IReadOnlyList<SensorSummary> DropFalseReadings(IReadOnlyList<SensorSummary> sensors)
    {
        if (WereRead(sensors))
            return sensors;

        var cpus = FindDevices(sensors);
        return [.. sensors.Where(s => s.Type == "Load" || !cpus.Contains(s.Device))];
    }

    private static HashSet<string> FindDevices(IReadOnlyList<SensorSummary> sensors) =>
        [.. sensors.Where(s => s.Type == "Load" && s.Name.StartsWith("CPU ", StringComparison.Ordinal)).Select(s => s.Device)];
}
