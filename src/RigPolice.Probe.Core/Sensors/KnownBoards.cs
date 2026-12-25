namespace RigPolice.Probe.Core.Sensors;

/// <summary>
/// Boards whose sensors were compared with another monitoring program, and the names that had to be corrected.
/// </summary>
public static class KnownBoards
{
    // Key: the MSI model number or another part of the board name that identifies it.
    private static readonly Dictionary<string, Dictionary<string, string>> VoltageNames = new()
    {
        // Compared with HWiNFO at idle and under load on 2026-12-25.
        ["(MS-7E13)"] = new() { ["DIMM"] = "CPU VDD2", ["VRef"] = "CPU AUX" },
    };

    public static bool Contains(string? board) => Find(board) is not null;

    internal static string CorrectVoltageName(string? board, string name) =>
        Find(board)?.GetValueOrDefault(name) ?? name;

    private static Dictionary<string, string>? Find(string? board) =>
        VoltageNames.FirstOrDefault(b => board?.Contains(b.Key, StringComparison.Ordinal) == true).Value;
}
