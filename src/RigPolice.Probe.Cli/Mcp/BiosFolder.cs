using ModelContextProtocol;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;

namespace RigPolice.Probe.Cli.Mcp;

internal sealed record FoundImage(string? Path, string? Note);

internal sealed class BiosFolder(string path, bool allowUnknownVersion)
{
    private const long MaxImageSize = 256 * 1024 * 1024;

    public FirmwareImage Load(string name)
    {
        const string missing = "Use an existing unpacked image name relative to the BIOS folder, without links.";
        FileSystemInfo entry = new DirectoryInfo(path);
        foreach (var part in name.Split('/', '\\'))
        {
            if (part is "" or "." or ".." || part.Contains(':') || entry is not DirectoryInfo directory ||
                directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new McpException(missing);

            var matches = directory.EnumerateFileSystemInfos()
                .Where(item => item.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            entry = matches is [var match] ? match : throw new McpException(missing);
        }

        if (entry is not FileInfo file || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new McpException(missing);
        if (file.Length > MaxImageSize)
            throw new McpException($"BIOS images must not exceed {MaxImageSize} bytes.");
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
        var sameDate = matches[ImageMatch.DateOnly].ToList();
        var installed = $"{board.BiosVersion} ({board.BiosDate})";

        return (exact, sameDate) switch
        {
            ([var image], _) => Use(image),
            ([], [var image]) when allowUnknownVersion => Use(image),
            ([], []) => Skip(
                $"there is no image of the installed BIOS {installed} in {path}. To add them, the user downloads exactly this "
                + $"version for {board.Vendor} {board.Model} from the board vendor and unpacks it into this folder."),
            ([], _) when !allowUnknownVersion => Skip(
                $"{string.Join(", ", sameDate)} has the right build date, but does not state version {board.BiosVersion}, as on "
                + "ASRock boards. If the user is sure that it is the installed version for this board, they start the server with "
                + "--allow-unknown-version or turn on this setting in the client."),
            _ => Skip(
                $"several images match BIOS {installed}: {string.Join(", ", exact.Count > 0 ? exact : sameDate)}. The user keeps only "
                + $"the one for {board.Vendor} {board.Model}."),
        };

        static FoundImage Use(string image) => new(image, $"BIOS settings were read with {image}.");
        static FoundImage Skip(string reason) => new(null, $"No BIOS settings: {reason}");
    }

    private static ImageMatch Compare(string file, BoardInfo board)
    {
        try
        {
            return FirmwareImage.Parse(File.ReadAllBytes(file)).Compare(board.BiosVersion ?? "", board.BiosDate ?? "");
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return ImageMatch.None;
        }
    }
}
