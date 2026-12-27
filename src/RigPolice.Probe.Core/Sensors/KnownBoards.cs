namespace RigPolice.Probe.Core.Sensors;

/// <summary>
/// Boards whose sensors were compared with another monitoring program, and the voltages whose names had to be corrected.
/// </summary>
/// <remarks>
/// The monitoring chip knows only input numbers. The board decides what each input measures, so a table is the only source.
/// </remarks>
public static class KnownBoards
{
    // Key: the MSI model number or another part of the board name that identifies it.
    // Value: names by sensor identifier. It holds the chip and its input, and does not depend on the name in the library.
    private static readonly Dictionary<string, Dictionary<string, string>> VoltageNames = new()
    {
        // Compared with HWiNFO at idle and under load on 2026-12-25.
        ["(MS-7E13)"] = new()
        {
            ["/lpc/nct6687d/0/voltage/4"] = "CPU VDD2",
            ["/lpc/nct6687d/0/voltage/10"] = "CPU AUX",
        },
    };

    /// <summary>
    /// Whether the readings match a compared board. False if a corrected input is missing, because then the library
    /// numbers the inputs differently or could not read the chip.
    /// </summary>
    public static bool AreVerified(string? board, IReadOnlyList<SensorSummary> sensors) =>
        Find(board) is { } names && names.Values.All(name => sensors.Any(s => s.Type == "Voltage" && s.Name == name));

    /// <param name="id">Sensor identifier from LibreHardwareMonitor.</param>
    /// <param name="name">Name to use if there is no correction.</param>
    internal static string CorrectName(string? board, string id, string name) => Find(board)?.GetValueOrDefault(id) ?? name;

    internal static bool Contains(string board) => Find(board) is not null;

    private static Dictionary<string, string>? Find(string? board) =>
        VoltageNames.FirstOrDefault(b => board?.Contains(b.Key, StringComparison.Ordinal) == true).Value;
}
