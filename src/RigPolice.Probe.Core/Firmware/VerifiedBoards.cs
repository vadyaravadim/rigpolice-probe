namespace RigPolice.Probe.Core.Firmware;

/// <summary>Boards where the settings Probe reads were compared with the BIOS menu.</summary>
public static class VerifiedBoards
{
    // A part of the board name that identifies it.
    private static readonly string[] Boards = ["(MS-7E13)"];

    public static bool Contains(string? board) =>
        board is not null && Boards.Any(b => board.Contains(b, StringComparison.Ordinal));
}
