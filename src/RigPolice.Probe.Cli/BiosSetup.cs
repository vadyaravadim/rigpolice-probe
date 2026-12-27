using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;

namespace RigPolice.Probe.Cli;

internal sealed partial class BiosSetup(
    string folder, string downloads, bool allowUnknownVersion, BiosCatalog catalog, Action<Uri> open, TextReader input, TextWriter output)
{
    private const int MaxRecentFiles = 10;
    private const long MinImageSize = 1024 * 1024;

    private readonly BiosFolder _images = new(folder, allowUnknownVersion, catalog);

    [SupportedOSPlatform("windows")]
    public static BiosSetup Create(bool allowUnknownVersion, TextWriter output) => new(
        ProbeHome.Bios, ProbeHome.FindDownloads(), allowUnknownVersion, BiosCatalog.Embedded, OpenBrowser, Console.In, output);

    public string? Ensure(BoardInfo board)
    {
        var found = _images.Find(board);
        if (found.IsMissing && Get(board))
            found = _images.Find(board);

        output.WriteLine(found switch
        {
            { Path: { } path } => $"BIOS image: {path}",
            { IsMissing: true } => $"No BIOS image. You can also unpack BIOS {board.BiosVersion} for {board.Vendor} {board.Model} into {folder}.",
            _ => found.Note,
        });
        return found.Path;
    }

    public static Uri? FindSupportPage(BoardInfo board)
    {
        var model = MsiBoardCode().Replace(board.Model ?? "", "").Trim();
        var isPlain = PlainName().IsMatch(model);
        return BiosCatalog.FindDomain(board.Vendor) switch
        {
            "msi.com" => new(isPlain
                ? $"https://www.msi.com/Motherboard/{model.Replace(' ', '-')}/support#bios"
                : "https://www.msi.com/support/download"),
            "asus.com" => new(isPlain
                ? $"https://www.asus.com/supportonly/{model.Replace(" ", "%20")}/HelpDesk_BIOS/"
                : "https://www.asus.com/support/download-center/"),
            "asrock.com" => new("https://www.asrock.com/support/index.asp?cat=BIOS"),
            "gigabyte.com" => new("https://www.gigabyte.com/Support/Consumer/Download"),
            _ => null,
        };
    }

    private bool Get(BoardInfo board)
    {
        var known = catalog.Find(board);
        if ((known?.Url ?? FindSupportPage(board)) is not { } page)
            return false;

        output.WriteLine($"Probe needs the image of BIOS {board.BiosVersion} ({board.BiosDate}) to read BIOS settings.");
        output.WriteLine(known is null
            ? $"It can open the vendor's support site in your browser. Find {board.Model} there and download BIOS {board.BiosVersion}:"
            : "It can open the download from the board vendor in your browser:");
        output.WriteLine($"  {page.AbsoluteUri}");
        output.WriteLine("Probe itself does not go online. The image is only read, never flashed.");
        output.Write("Open the browser? [y/N] ");
        if (input.ReadLine()?.Trim().ToUpperInvariant() is not ("Y" or "YES"))
            return false;

        var opened = DateTime.UtcNow;
        try
        {
            open(page);
        }
        catch (Win32Exception exception)
        {
            output.WriteLine($"The browser did not open: {exception.Message} Open the address yourself.");
        }

        if (known is not null && FindSupportPage(board) is { } supportPage)
        {
            output.WriteLine($"If the download did not start, find BIOS {board.BiosVersion} for {board.Model} here:");
            output.WriteLine($"  {supportPage.AbsoluteUri}");
        }

        while (true)
        {
            output.WriteLine();
            output.WriteLine($"When the download is finished, press Enter. Probe looks for the new zip in {downloads}.");
            output.Write("If you downloaded it earlier or to another folder, enter its path. To stop, enter n: ");
            if (input.ReadLine()?.Trim().Trim('"') is not { } answer || answer.Equals("n", StringComparison.OrdinalIgnoreCase))
                return false;

            var files = answer.Length > 0 ? [answer] : FindDownloaded(known, opened);
            if (files.Any(file => Import(file, board, known?.Sha256)))
                return true;
            output.WriteLine($"There is no image of BIOS {board.BiosVersion} ({board.BiosDate}) in "
                + $"{(files.Count == 0 ? "that folder yet" : string.Join(", ", files.Select(Path.GetFileName)))}.");
        }
    }

    private List<string> FindDownloaded(CatalogImage? known, DateTime opened)
    {
        var name = known is null ? null : Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(known.Url.AbsolutePath));
        return !Directory.Exists(downloads) ? [] : [.. new DirectoryInfo(downloads).EnumerateFiles("*.zip")
            .Where(f => f.CreationTimeUtc >= opened || (name is not null && f.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(f => f.CreationTimeUtc)
            .Take(MaxRecentFiles)
            .Select(f => f.FullName)];
    }

    private bool Import(string file, BoardInfo board, string? sha256)
    {
        try
        {
            using var archive = ZipFile.OpenRead(file);
            foreach (var entry in archive.Entries.Where(e => e.Length is >= MinImageSize and <= BiosFolder.MaxImageSize))
            {
                var content = new byte[entry.Length];
                using (var stream = entry.Open())
                    stream.ReadExactly(content);
                if (!Matches(content, board, sha256))
                    continue;

                Save(content, Path.Combine(Directory.CreateDirectory(folder).FullName, Path.GetFileName(entry.Name)));
                return true;
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            output.WriteLine($"{file}: {exception.Message}");
        }

        return false;
    }

    private static void Save(byte[] content, string path)
    {
        if (File.Exists(path))
            throw new InvalidDataException($"{path} already exists, but it is not the right image. Move it away and try again.");

        var temporary = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static bool Matches(byte[] content, BoardInfo board, string? sha256)
    {
        try
        {
            var image = FirmwareImage.Parse(content);
            return image.Compare(board.BiosVersion ?? "", board.BiosDate ?? "") switch
            {
                not ImageMatch.None when sha256 is not null => sha256 == BiosCatalog.Hash(content),
                ImageMatch.Exact => IsSameModel(image),
                ImageMatch.DateOnly => BiosCatalog.FindDomain(board.Vendor) == "asrock.com" && IsSameModel(image),
                _ => false,
            };
        }
        catch (InvalidDataException)
        {
            return false;
        }

        bool IsSameModel(FirmwareImage image) => BiosCatalog.GetModelKey(image.ReadBoard().Model ?? "")
            .Equals(BiosCatalog.GetModelKey(board.Model?.Trim() ?? ""), StringComparison.OrdinalIgnoreCase);
    }

    private static void OpenBrowser(Uri page)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var process = Process.Start(new ProcessStartInfo(explorer, $"\"{page.AbsoluteUri}\""));
    }

    [GeneratedRegex(@"\s*\(MS-[0-9A-Z]{4}\)\z")]
    private static partial Regex MsiBoardCode();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9 ._-]*\z")]
    private static partial Regex PlainName();
}
