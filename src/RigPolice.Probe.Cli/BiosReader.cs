using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class BiosReader
{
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
