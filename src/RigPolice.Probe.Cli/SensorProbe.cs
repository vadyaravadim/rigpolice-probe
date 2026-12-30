using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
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
    public static Reading<SensorSummary> MeasureInstalled(
        int seconds, TextWriter errors, Action<int>? onSecond = null, CancellationToken cancellationToken = default)
    {
        if (!Environment.IsPrivilegedProcess)
            throw new UnauthorizedAccessException("Reading sensors requires administrator rights.");

        var board = BoardInfo.Read().Model;
        var isDriverInstalled = SensorReader.IsDriverInstalled;
        if (!isDriverInstalled)
            errors.WriteLine($"Warning: {MissingDriver}");

        errors.WriteLine($"Measuring for {seconds} s...");
        var reading = Measure(board, isDriverInstalled, seconds, onSecond, cancellationToken);
        PrintSummary(reading, KnownBoards.AreVerified(board, reading.Values), errors);
        return reading;
    }

    /// <summary>The missing driver is not repeated here: it is reported before the measurement.</summary>
    internal static void PrintSummary(Reading<SensorSummary> reading, bool isVerified, TextWriter errors)
    {
        if (reading.Timing is { } timing)
            errors.WriteLine($"Samples: {timing.Samples} in {timing.ElapsedSeconds:0.#} s. Drives were read only before and after.");

        foreach (var warning in reading.Warnings.Where(warning => warning != MissingDriver))
            errors.WriteLine($"Warning: {warning}");
        if (reading.Warnings.Count == 0 && !isVerified)
            errors.WriteLine(
                "Warning: motherboard sensors are not verified on this board, so their names and values may be wrong.");
    }

    [SupportedOSPlatform("windows")]
    private static Reading<SensorSummary> Measure(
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
