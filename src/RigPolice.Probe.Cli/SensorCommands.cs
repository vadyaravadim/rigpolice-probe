using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

[SupportedOSPlatform("windows")]
internal static class SensorCommands
{
    public static int PrintPowerLimits()
    {
        if (!Environment.IsPrivilegedProcess)
            throw new UnauthorizedAccessException("Reading CPU power limits requires administrator rights.");

        if (IntelRapl.Read() is not { } limits)
        {
            Console.Error.WriteLine("Power limits unavailable. Requires Intel Raptor Lake and PawnIO with MSR access.");
            return ExitCode.Failure;
        }

        Console.WriteLine("Intel RAPL package limits (MSR 0x610, units from 0x606)");
        Console.WriteLine($"  PL1: {limits.Pl1Watts} W ({State(limits.Pl1Enabled)})");
        Console.WriteLine($"  PL2: {limits.Pl2Watts} W ({State(limits.Pl2Enabled)})");
        Console.WriteLine($"  Tau (PL1): {limits.TauSeconds} s");
        Console.WriteLine("These are programmed values, not measured power. Other limits may apply.");
        return ExitCode.Success;

        static string State(bool enabled) => enabled ? "enabled" : "disabled";
    }

    public static int Read(int seconds, string? output)
    {
        using var measurement = Measurement.Start();
        var reading = Measure(seconds);

        if (output is not null)
        {
            SnapshotCommands.Save(Snapshot.Create(BoardInfo.Read(), seconds: seconds, sensors: reading), output);
            return ExitCode.Success;
        }

        foreach (var device in reading.Values.GroupBy(s => s.Device))
        {
            Console.WriteLine();
            Console.WriteLine(device.Key);
            Console.WriteLine($"  {"",-12} {"",-32} {"Min",10} {"Average",10} {"Max",10}");
            foreach (var sensor in device)
                Console.WriteLine($"  {sensor.Type,-12} {sensor.Name,-32} "
                    + $"{sensor.Min,10:0.###} {sensor.Average,10:0.###} {sensor.Max,10:0.###} {sensor.Unit}");
        }

        return ExitCode.Success;
    }

    public static Reading<SensorSummary> Measure(
        int seconds, Action<int>? onSecond = null, CancellationToken cancellationToken = default)
    {
        if (!Environment.IsPrivilegedProcess)
            throw new UnauthorizedAccessException("Reading sensors requires administrator rights.");

        var board = BoardInfo.Read().Model;
        List<string> warnings = [];
        if (!SensorReader.IsDriverInstalled)
            Warn("The PawnIO driver is not installed, so CPU temperatures, clocks, voltages and power and all motherboard sensors are missing. "
                + "Install it from https://pawnio.eu or with: winget install --id namazso.PawnIO --exact");

        Console.Error.WriteLine($"Measuring for {seconds} s...");
        var (sensors, timing) = SensorReader.Read(board, seconds, onSecond, cancellationToken);
        Console.Error.WriteLine($"Samples: {timing.Samples} in {timing.ElapsedSeconds:0.#} s. Drives were read only before and after.");

        if (SensorReader.IsDriverInstalled && !CpuSensors.WereRead(sensors))
            Warn("The PawnIO driver is installed, but CPU temperatures, clocks, voltages and power could not be read. "
                + "Motherboard sensors may be missing too. Restart Windows or reinstall the driver. "
                + "An anti-cheat may block it, or the CPU may be too new for Probe.");
        else if (SensorReader.IsDriverInstalled && !KnownBoards.AreVerified(board, sensors))
            Console.Error.WriteLine(
                "Warning: motherboard sensors are not verified on this board, so their names and values may be wrong.");
        return new(sensors, warnings) { Timing = timing };

        void Warn(string text)
        {
            warnings.Add(text);
            Console.Error.WriteLine($"Warning: {text}");
        }
    }
}
