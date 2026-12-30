using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

/// <summary>Takes a snapshot of this PC, the same for the command line and the MCP server.</summary>
internal static class SnapshotTaker
{
    [SupportedOSPlatform("windows")]
    public static Snapshot Take(
        string? imagePath, int seconds, bool allowUnknownVersion, TextWriter errors, Action<int>? onSecond = null,
        CancellationToken cancellationToken = default)
    {
        // Settings first: a wrong image should fail before the long measurement.
        var settings = imagePath is null ? null : BiosReader.ReadInstalled(imagePath, allowUnknownVersion, errors);
        var sensors = SensorProbe.MeasureInstalled(seconds, errors, onSecond, cancellationToken);

        return Snapshot.Create(BoardInfo.Read(), settings, seconds, sensors, PcInfo.Read()) with
        {
            IntelRapl = IntelRapl.Read(),
        };
    }
}
