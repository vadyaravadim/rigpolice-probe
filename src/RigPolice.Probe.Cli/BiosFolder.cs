using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;

namespace RigPolice.Probe.Cli;

internal sealed record FoundImage(string? Path, string? Note, bool IsMissing = false);

internal sealed class BiosFolder(string path, bool allowUnknownVersion, BiosCatalog? catalog = null)
{
    private readonly BiosCatalog _catalog = catalog ?? BiosCatalog.Embedded;
    internal const long MaxImageSize = 256 * 1024 * 1024;

    /// <exception cref="InvalidDataException">The name is not of an image inside the folder.</exception>
    public FirmwareImage Load(string name)
    {
        const string missing = "Use an existing unpacked image name relative to the BIOS folder, without links.";
        FileSystemInfo entry = new DirectoryInfo(path);
        foreach (var part in name.Split('/', '\\'))
        {
            if (part is "" or "." or ".." || part.Contains(':') || entry is not DirectoryInfo directory ||
                directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException(missing);

            var matches = directory.EnumerateFileSystemInfos()
                .Where(item => item.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            entry = matches is [var match] ? match : throw new InvalidDataException(missing);
        }

        if (entry is not FileInfo file || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException(missing);
        if (file.Length > MaxImageSize)
            throw new InvalidDataException($"BIOS images must not exceed {MaxImageSize} bytes.");
        return FirmwareImage.Parse(File.ReadAllBytes(file.FullName));
    }

    public FoundImage Find(BoardInfo board)
    {
        var matches = Directory.CreateDirectory(path)
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => f.Length <= MaxImageSize)
            .Select(f => f.FullName)
            .ToLookup(f => Compare(f, board));
        var exact = matches[ImageMatch.Exact].ToList();
        var sameDate = matches[ImageMatch.DateOnly].Concat(matches[ImageMatch.UnknownBoard]).ToList();
        var installed = $"{board.BiosVersion} ({board.BiosDate})";

        return (exact, sameDate) switch
        {
            ([var image], _) => Use(image),
            ([], [var image]) when allowUnknownVersion => Use(image),
            ([], []) => Skip(
                $"there is no image of the installed BIOS {installed} in {path}. To add them, run rigprobe init "
                + $"in a terminal, or download exactly this version for {board.Vendor} {board.Model} from the board vendor and "
                + "unpack it into this folder.") with
            { IsMissing = true },
            ([], _) when !allowUnknownVersion => Skip(
                $"{string.Join(", ", sameDate)} has the right build date, but does not confirm both the board and version "
                + $"{board.BiosVersion}. ASRock images do not state their version. If it is certainly the installed version for this "
                + "board, add --allow-unknown-version to the command, or turn on this setting in the AI client."),
            _ => Skip(
                $"several images match BIOS {installed}: {string.Join(", ", exact.Count > 0 ? exact : sameDate)}. Only the "
                + $"one for {board.Vendor} {board.Model} should stay there."),
        };

        static FoundImage Use(string image) => new(image, $"BIOS settings were read with {image}.");
        static FoundImage Skip(string reason) => new(null, $"No BIOS settings: {reason}");
    }

    private ImageMatch Compare(string file, BoardInfo board)
    {
        try
        {
            var content = File.ReadAllBytes(file);
            var match = FirmwareImage.Parse(content).Compare(board);
            if (match is not (ImageMatch.DateOnly or ImageMatch.UnknownBoard) || _catalog.Find(board) is null)
                return match;
            return _catalog.Confirms(content, board) ? ImageMatch.Exact
                : allowUnknownVersion ? match
                : ImageMatch.None;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return ImageMatch.None;
        }
    }
}
