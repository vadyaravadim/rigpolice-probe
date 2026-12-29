using System.Text;
using RigPolice.Probe.Core.Pc;

namespace RigPolice.Probe.Core.Firmware.Image;

/// <summary>One driver or data file inside a BIOS image.</summary>
internal sealed record FirmwareFile(IReadOnlyList<ReadOnlyMemory<byte>> Sections);

public enum ImageMatch
{
    /// <summary>The image was built on another date, so it is another version.</summary>
    None,

    /// <summary>The board and build date match, but the version is not in the image, as on ASRock boards.</summary>
    DateOnly,

    Exact,
    OtherBoard,
    UnknownBoard,
}

/// <summary>An unpacked BIOS update file.</summary>
public sealed class FirmwareImage
{
    private readonly IReadOnlyList<FirmwareFile> _files;

    internal FirmwareImage(IReadOnlyList<FirmwareFile> files, IReadOnlyList<string> warnings)
    {
        _files = files;
        Warnings = warnings;
    }

    /// <summary>Parts of the image that could not be read, so settings may be missing.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <exception cref="InvalidDataException">The file is not a readable UEFI image.</exception>
    public static FirmwareImage Parse(ReadOnlyMemory<byte> image) => FirmwareVolumeReader.Read(image);

    /// <summary>
    /// Settings move between BIOS versions, so an image may only be used with the version it was built for.
    /// The SMBIOS defaults inside the image hold the build date and, for most vendors, the version.
    /// </summary>
    public ImageMatch Compare(BoardInfo installed)
    {
        if (string.IsNullOrEmpty(installed.BiosVersion) || string.IsNullOrEmpty(installed.BiosDate))
            return ImageMatch.None;

        var version = Encoding.ASCII.GetBytes($"\0{installed.BiosVersion}\0{installed.BiosDate}\0");
        var date = Encoding.ASCII.GetBytes($"\0{installed.BiosDate}\0");
        var sections = _files.SelectMany(f => f.Sections).ToList();

        if (!sections.Any(s => s.Span.IndexOf(date) >= 0))
            return ImageMatch.None;

        return IsSameModel(installed.Model?.Trim() ?? "") switch
        {
            null => ImageMatch.UnknownBoard,
            false => ImageMatch.OtherBoard,
            true when sections.Any(s => s.Span.IndexOf(version) >= 0) => ImageMatch.Exact,
            true => ImageMatch.DateOnly,
        };
    }

    private bool? IsSameModel(string installed)
    {
        if (!IsIdentity(installed))
            return null;

        try
        {
            return BoardInfo.GetModelKey(ReadBoard().Model ?? "")
                .Equals(BoardInfo.GetModelKey(installed), StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public BoardInfo ReadBoard()
    {
        ReadOnlySpan<byte> biosHeader = [0, 0x1A, 0, 0, 1, 2];
        BoardInfo? found = null;
        foreach (var section in _files.SelectMany(file => file.Sections))
        {
            var rest = section.Span;
            while (rest.IndexOf(biosHeader) is var index && index >= 0)
            {
                var tables = rest[index..];
                rest = tables[biosHeader.Length..];
                if (!SmbiosStructure.TryRead(ref tables, out var bios, out var biosTexts) ||
                    !SmbiosStructure.TryRead(ref tables, out var system, out _) || system[0] != 1 ||
                    !SmbiosStructure.TryRead(ref tables, out var board, out var texts) ||
                    board.Length < 15 || board[0] != 2 || board[13] != 0x0A)
                    continue;

                var vendor = SmbiosStructure.Text(board, 4, texts);
                var model = SmbiosStructure.Text(board, 5, texts);
                var version = SmbiosStructure.Text(bios, 5, biosTexts);
                var date = SmbiosStructure.Text(bios, 8, biosTexts);
                if (!IsIdentity(vendor) || !IsIdentity(model) || !IsIdentity(version) || !IsIdentity(date))
                    throw new InvalidDataException("Incomplete SMBIOS identity in the BIOS image.");

                var candidate = new BoardInfo(vendor, model, version, date);
                if (found is not null && found != candidate)
                    throw new InvalidDataException("Conflicting SMBIOS identities in the BIOS image.");
                found = candidate;
            }
        }

        return found ?? throw new InvalidDataException("Cannot identify the board from SMBIOS in the BIOS image.");
    }

    private static bool IsIdentity(string text) => text.Length > 0 && !text.Any(char.IsControl) &&
        !text.Contains('?') && text.ToUpperInvariant() is not
            ("DEFAULT STRING" or "TO BE FILLED BY O.E.M." or "UNKNOWN" or "SYSTEM PRODUCT NAME" or "BASE BOARD PRODUCT NAME");

    public IReadOnlyList<BiosSetting> ReadSettings()
    {
        var defaults = StandardDefaults.Read(_files);
        return
        [
            .. HiiReader.FindForms(_files)
                .SelectMany(form => new IfrParser(form).Parse())
                .Select(setting => setting with { DefaultValue = defaults.Find(setting) ?? setting.DefaultValue }),
        ];
    }
}
