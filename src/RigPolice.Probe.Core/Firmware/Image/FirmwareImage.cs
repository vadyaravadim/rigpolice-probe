using System.Text;

namespace RigPolice.Probe.Core.Firmware.Image;

/// <summary>One driver or data file inside a BIOS image.</summary>
internal sealed record FirmwareFile(IReadOnlyList<ReadOnlyMemory<byte>> Sections);

public enum ImageMatch
{
    /// <summary>The image was built on another date, so it is another version.</summary>
    None,

    /// <summary>Only the build date matches. ASRock images do not state their version.</summary>
    DateOnly,

    Exact,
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
    public ImageMatch Compare(string biosVersion, string biosDate)
    {
        if (biosVersion.Length == 0 || biosDate.Length == 0)
            return ImageMatch.None;

        var version = Encoding.ASCII.GetBytes($"\0{biosVersion}\0{biosDate}\0");
        var date = Encoding.ASCII.GetBytes($"\0{biosDate}\0");
        var sections = _files.SelectMany(f => f.Sections).ToList();

        return sections.Any(s => s.Span.IndexOf(version) >= 0) ? ImageMatch.Exact
            : sections.Any(s => s.Span.IndexOf(date) >= 0) ? ImageMatch.DateOnly
            : ImageMatch.None;
    }

    public IReadOnlyList<BiosSetting> ReadSettings() =>
        [.. HiiReader.FindForms(_files).SelectMany(form => new IfrParser(form).Parse())];
}
