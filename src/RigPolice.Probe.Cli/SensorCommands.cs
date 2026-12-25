using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

[SupportedOSPlatform("windows")]
internal static class SensorCommands
{
    public static int Read(int seconds, string? output)
    {
        var sensors = Measure(seconds);

        if (output is not null)
        {
            SnapshotCommands.Save(Snapshot.Create(BoardInfo.Read(), seconds: seconds, sensors: sensors), output);
            return ExitCode.Success;
        }

        foreach (var device in sensors.GroupBy(s => s.Device))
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

    public static IReadOnlyList<SensorSummary> Measure(
        int seconds, Action<int>? onSecond = null, CancellationToken cancellationToken = default)
    {
        if (!Environment.IsPrivilegedProcess)
            throw new UnauthorizedAccessException("Reading sensors requires administrator rights.");

        var board = BoardInfo.Read().Model;
        if (!SensorReader.IsDriverInstalled)
            Console.Error.WriteLine("""
                Warning: the PawnIO driver is not installed. CPU temperatures, clocks and power
                and all motherboard sensors will be missing. Install it from https://pawnio.eu or with:
                  winget install --id namazso.PawnIO --exact
                """);

        Console.Error.WriteLine($"Measuring for {seconds} s...");
        var sensors = SensorReader.Read(board, seconds, onSecond, cancellationToken);

        if (SensorReader.IsDriverInstalled && !KnownBoards.AreVerified(board, sensors))
            Console.Error.WriteLine(
                "Warning: motherboard sensors are not verified on this board, so their names and values may be wrong.");
        return sensors;
    }
}
