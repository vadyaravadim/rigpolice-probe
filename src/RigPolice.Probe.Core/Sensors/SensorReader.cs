using System.Runtime.Versioning;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace RigPolice.Probe.Core.Sensors;

/// <summary>
/// Reads sensors through LibreHardwareMonitor. Needs administrator rights, and the PawnIO driver
/// for CPU temperatures, clocks and power and for all motherboard sensors.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SensorReader
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    public static bool IsDriverInstalled => PawnIo.IsInstalled;

    /// <param name="board">Board model, to correct names on known boards.</param>
    /// <param name="seconds">How long to measure. Sensors are read once a second.</param>
    public static IReadOnlyList<SensorSummary> Read(string? board, int seconds)
    {
        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = true,
        };

        try
        {
            computer.Open();

            // Power and load are differences between two readings, so the first one is not used.
            foreach (var hardware in computer.Hardware)
                Update(hardware);

            var samples = new SensorSamples();
            for (var i = 0; i < seconds; i++)
            {
                Thread.Sleep(Interval);
                foreach (var hardware in computer.Hardware)
                {
                    Update(hardware);
                    Collect(board, hardware, samples);
                }
            }

            return samples.Summarize();
        }
        finally
        {
            computer.Close();
        }
    }

    private static void Update(IHardware hardware)
    {
        hardware.Update();
        foreach (var child in hardware.SubHardware)
            Update(child);
    }

    private static void Collect(string? board, IHardware hardware, SensorSamples samples)
    {
        foreach (var sensor in hardware.Sensors)
        {
            var isBoardVoltage = hardware.HardwareType == HardwareType.SuperIO && sensor.SensorType == SensorType.Voltage;
            var name = isBoardVoltage ? KnownBoards.CorrectVoltageName(board, sensor.Name) : sensor.Name;
            samples.Add(sensor.Identifier.ToString(), hardware.Name, sensor.SensorType.ToString(), name,
                Unit(sensor.SensorType), sensor.Value);
        }

        foreach (var child in hardware.SubHardware)
            Collect(board, child, samples);
    }

    private static string Unit(SensorType type) => type switch
    {
        SensorType.Voltage => "V",
        SensorType.Current => "A",
        SensorType.Power => "W",
        SensorType.Clock => "MHz",
        SensorType.Temperature => "°C",
        SensorType.Load or SensorType.Control or SensorType.Level or SensorType.Humidity => "%",
        SensorType.Frequency => "Hz",
        SensorType.Fan => "RPM",
        SensorType.Flow => "L/h",
        SensorType.Data => "GB",
        SensorType.SmallData => "MB",
        SensorType.Throughput => "B/s",
        SensorType.TimeSpan => "s",
        SensorType.Timing => "ns",
        SensorType.Energy => "mWh",
        SensorType.Noise => "dBA",
        SensorType.Conductivity => "µS/cm",
        _ => "",
    };
}
