using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class SensorCommands
{
    [SupportedOSPlatform("windows")]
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

    [SupportedOSPlatform("windows")]
    public static int Read(int seconds, string? output)
    {
        using var measurement = Measurement.Start();
        var reading = Measure(seconds, Console.Error);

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

    [SupportedOSPlatform("windows")]
    public static Reading<SensorSummary> Measure(
        int seconds, TextWriter errors, Action<int>? onSecond = null, CancellationToken cancellationToken = default)
    {
        if (!Environment.IsPrivilegedProcess)
            throw new UnauthorizedAccessException("Reading sensors requires administrator rights.");

        var board = BoardInfo.Read().Model;
        var isDriverInstalled = SensorReader.IsDriverInstalled;
        if (!isDriverInstalled)
            errors.WriteLine($"Warning: {SensorProbe.MissingDriver}");

        errors.WriteLine($"Measuring for {seconds} s...");
        var reading = SensorProbe.Measure(board, isDriverInstalled, seconds, onSecond, cancellationToken);
        PrintSummary(reading, KnownBoards.AreVerified(board, reading.Values), errors);
        return reading;
    }

    /// <summary>The missing driver is not repeated here: it is reported before the measurement.</summary>
    internal static void PrintSummary(Reading<SensorSummary> reading, bool isVerified, TextWriter errors)
    {
        if (reading.Timing is { } timing)
            errors.WriteLine($"Samples: {timing.Samples} in {timing.ElapsedSeconds:0.#} s. Drives were read only before and after.");

        foreach (var warning in reading.Warnings.Where(warning => warning != SensorProbe.MissingDriver))
            errors.WriteLine($"Warning: {warning}");
        if (reading.Warnings.Count == 0 && !isVerified)
            errors.WriteLine(
                "Warning: motherboard sensors are not verified on this board, so their names and values may be wrong.");
    }
}
