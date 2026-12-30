using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class BiosReader
{
    /// <exception cref="InvalidDataException">The image is not for the installed board and BIOS version.</exception>
    [SupportedOSPlatform("windows")]
    public static Reading<BiosSettingValue> ReadInstalled(string imagePath, bool allowUnknownVersion, TextWriter errors)
    {
        var board = BoardInfo.Read();
        var reading = Read(
            board, File.ReadAllBytes(imagePath), allowUnknownVersion, BiosCatalog.Embedded, WindowsFirmware.ReadVariables);
        PrintSummary(reading, VerifiedBoards.Contains(board.Model), errors);
        return reading;
    }

    internal static void PrintSummary(Reading<BiosSettingValue> reading, bool isVerified, TextWriter errors)
    {
        foreach (var warning in reading.Warnings)
            errors.WriteLine($"Warning: {warning}");
        if (!isVerified)
            errors.WriteLine(
                "Warning: values are not verified on this board, so they may be wrong. Compare them with the BIOS menu.");
        errors.WriteLine($"Read {reading.Values.Count} of {reading.Total} settings. The rest are not stored in a readable variable.");
    }

    /// <exception cref="InvalidDataException">The image is not for the installed board and BIOS version.</exception>
    public static Reading<BiosSettingValue> Read(
        BoardInfo board, byte[] content, bool allowUnknownVersion, BiosCatalog catalog,
        Func<IReadOnlyList<UefiVariable>> readVariables)
    {
        var image = FirmwareImage.Parse(content);

        switch (image.Compare(board))
        {
            case ImageMatch.None:
                throw new InvalidDataException(
                    $"This image is not BIOS {board.BiosVersion} ({board.BiosDate}), which is installed. "
                    + "Values would be wrong, so nothing was read.");

            case ImageMatch.OtherBoard:
                throw new InvalidDataException(
                    $"This image is for {image.ReadBoard().Model}, but {board.Vendor} {board.Model} is installed. "
                    + "Values would be wrong, so nothing was read.");

            case ImageMatch.DateOnly or ImageMatch.UnknownBoard when !allowUnknownVersion && !catalog.Confirms(content, board):
                throw new InvalidDataException(
                    $"The build date matches, but the image does not confirm both the board and version {board.BiosVersion}. "
                    + "If you are sure that it is the installed version for this board, add --allow-unknown-version.");
        }

        var settings = image.ReadSettings();
        return new(
            BiosSettingValue.Read(settings, readVariables()),
            [.. image.Warnings.Select(w => $"Part of the BIOS image was not read, so settings may be missing: {w}")])
        {
            Total = settings.Count,
        };
    }
}
