using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Snapshots;

public sealed record IntelRaplComparison(IntelRapl Before, IntelRapl After)
{
    public bool Changed => Before != After;

    internal static IntelRaplComparison? Compare(Snapshot before, Snapshot after) =>
        before.IntelRapl is { } first && after.IntelRapl is { } second &&
        VersionComparison.HaveSameBoard(before.Board, after.Board)
            ? new(first, second) : null;
}
