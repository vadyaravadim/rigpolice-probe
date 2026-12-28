using System.Diagnostics;
using System.Runtime.Versioning;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace RigPolice.Probe.Core.Sensors;

/// <summary>
/// Reads sensors through LibreHardwareMonitor. Needs administrator rights, and the PawnIO driver
/// for CPU temperatures, clocks and power and for all motherboard sensors.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SensorReader
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    public static bool IsDriverInstalled
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            return Version.TryParse(key?.GetValue("DisplayVersion") as string, out _);
        }
    }

    /// <param name="board">Board model, to correct names on known boards.</param>
    /// <param name="seconds">How long to measure. Sensors are read once a second, drives only before and after.</param>
    public static (IReadOnlyList<SensorSummary> Sensors, SensorTiming Timing) Read(
        string? board, int seconds, Action<int>? onSecond = null, CancellationToken cancellationToken = default)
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

            var samples = new SensorSamples();
            var clock = Stopwatch.StartNew();
            var elapsed = Measure(
                () => computer.Hardware, hardware => hardware.HardwareType == HardwareType.Storage, seconds,
                () => clock.Elapsed, Wait, Update, hardware => Collect(board, hardware, samples), onSecond);

            return (samples.Summarize(), new SensorTiming(Math.Round(elapsed.TotalSeconds, 3), seconds));
        }
        finally
        {
            computer.Close();
        }

        void Wait(TimeSpan time)
        {
            cancellationToken.WaitHandle.WaitOne(time);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    internal static TimeSpan Measure<T>(
        Func<IEnumerable<T>> getDevices, Func<T, bool> isStorage, int seconds, Func<TimeSpan> clock, Action<TimeSpan> wait,
        Action<T> update, Action<T> collect, Action<int>? onSecond)
    {
        foreach (var device in getDevices().Where(isStorage))
            update(device);

        // Power and load are differences between two readings, so the first one is not used.
        var elapsed = Repeat(seconds, clock, wait, second =>
        {
            foreach (var device in getDevices().Where(d => !isStorage(d)))
            {
                update(device);
                if (second > 0)
                    collect(device);
            }

            if (second > 0)
                onSecond?.Invoke(second);
        });

        foreach (var device in getDevices().Where(isStorage))
        {
            update(device);
            collect(device);
        }

        return elapsed;
    }

    internal static TimeSpan Repeat(int seconds, Func<TimeSpan> clock, Action<TimeSpan> wait, Action<int> read)
    {
        var first = clock();
        for (var second = 0; ; second++)
        {
            var started = clock();
            read(second);
            if (second == seconds)
                return started - first;

            var rest = Interval - (clock() - started);
            wait(rest > TimeSpan.Zero ? rest : TimeSpan.Zero);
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
            var id = sensor.Identifier.ToString();
            samples.Add(id, hardware.Name, sensor.SensorType.ToString(), KnownBoards.CorrectName(board, id, sensor.Name),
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
