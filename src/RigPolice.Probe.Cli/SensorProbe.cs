using System.Runtime.Versioning;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class SensorProbe
{
    public const string MissingDriver =
        "The PawnIO driver is not installed, so CPU temperatures, clocks, voltages and power and all motherboard sensors are missing. "
        + "Install it from https://pawnio.eu or with: winget install --id namazso.PawnIO --exact";

    public const string UnreadableCpu =
        "The PawnIO driver is installed, but CPU temperatures, clocks, voltages and power could not be read. "
        + "Motherboard sensors may be missing too. Restart Windows or reinstall the driver. "
        + "An anti-cheat may block it, or the CPU may be too new for Probe.";

    [SupportedOSPlatform("windows")]
    public static Reading<SensorSummary> Measure(
        string? board, bool isDriverInstalled, int seconds, Action<int>? onSecond, CancellationToken cancellationToken)
    {
        var (sensors, timing) = SensorReader.Read(board, seconds, onSecond, cancellationToken);
        return new(sensors, FindProblem(isDriverInstalled, sensors) is { } problem ? [problem] : []) { Timing = timing };
    }

    internal static string? FindProblem(bool isDriverInstalled, IReadOnlyList<SensorSummary> sensors) =>
        !isDriverInstalled ? MissingDriver
        : !CpuSensors.WereRead(sensors) ? UnreadableCpu
        : null;
}
