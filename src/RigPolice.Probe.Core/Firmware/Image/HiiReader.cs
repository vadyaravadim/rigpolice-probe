using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RigPolice.Probe.Core.Firmware.Image;

/// <summary>A BIOS menu: its opcode stream (IFR) and the English texts that it refers to by number.</summary>
internal sealed record HiiForm(ReadOnlyMemory<byte> Opcodes, IReadOnlyDictionary<int, string> Texts);

/// <summary>
/// Finds menus inside firmware files. Vendors store them in different sections, so this scans for
/// form packages and accepts only those whose whole opcode stream is well formed.
/// </summary>
internal static class HiiReader
{
    private const byte FormPackage = 0x02;
    private const byte StringPackage = 0x04;
    private const int LanguageOffset = 46;

    public static IReadOnlyList<HiiForm> FindForms(IEnumerable<FirmwareFile> files)
    {
        // Backup volumes repeat the same menus, so keep one copy of each.
        var forms = new Dictionary<string, HiiForm>();

        foreach (var file in files)
        {
            var packages = file.Sections.SelectMany(FindFormPackages).ToList();
            if (packages.Count == 0)
                continue;

            var sharedTexts = file.Sections.Select(FindEnglishTexts).ToList();
            foreach (var (opcodes, following) in packages)
            {
                var texts = ReadAdjacentTexts(following.Span) ?? Merge(sharedTexts);
                var hash = Convert.ToHexString(SHA256.HashData(opcodes.Span));
                if (!forms.TryGetValue(hash, out var known) || known.Texts.Count == 0)
                    forms[hash] = new HiiForm(opcodes, texts);
            }
        }

        return [.. forms.Values];
    }

    private static IEnumerable<(ReadOnlyMemory<byte> Opcodes, ReadOnlyMemory<byte> Following)> FindFormPackages(
        ReadOnlyMemory<byte> data)
    {
        // Package header (24-bit length, type 2) followed by a form set opcode.
        ReadOnlyMemory<byte> marker = new byte[] { FormPackage, IfrOpcode.FormSet };
        var position = 0;

        while (data.Span[position..].IndexOf(marker.Span) is var found and >= 0)
        {
            var start = position + found - 3;
            position += found + 1;

            if (start < 0 || !TryReadPackage(data.Span[start..], out var length, out _))
                continue;

            var opcodes = data.Slice(start + 4, length - 4);
            if (!IfrParser.IsWellFormed(opcodes.Span))
                continue;

            yield return (opcodes, data[(start + length)..]);
            position = start + length;
        }
    }

    /// <summary>A form package is normally followed by its own string packages.</summary>
    private static Dictionary<int, string>? ReadAdjacentTexts(ReadOnlySpan<byte> data)
    {
        while (TryReadPackage(data, out var length, out var type))
        {
            if (type == StringPackage && HasEnglishTag(data[..length]))
                return HiiStrings.Read(data[..length]);

            data = data[length..];
        }

        return null;
    }

    private static Dictionary<int, string> FindEnglishTexts(ReadOnlyMemory<byte> section)
    {
        var texts = new Dictionary<int, string>();
        var data = section.Span;
        var position = 0;

        while (data[position..].IndexOf("en-US\0"u8) is var found and >= 0)
        {
            var start = position + found - LanguageOffset;
            position += found + 1;

            if (start >= 0 && TryReadPackage(data[start..], out var length, out var type) && type == StringPackage
                && HasEnglishTag(data.Slice(start, length)))
                AddMissing(texts, HiiStrings.Read(data.Slice(start, length)));
        }

        return texts;
    }

    private static bool HasEnglishTag(ReadOnlySpan<byte> package) =>
        package.Length > LanguageOffset + 6
        && package[LanguageOffset..].StartsWith("en-US\0"u8)
        && BinaryPrimitives.ReadUInt32LittleEndian(package[4..]) == LanguageOffset + 6;

    private static bool TryReadPackage(ReadOnlySpan<byte> data, out int length, out byte type)
    {
        length = 0;
        type = 0;
        if (data.Length < 4)
            return false;

        length = data[0] | data[1] << 8 | data[2] << 16;
        type = data[3];
        return type is >= 0x01 and <= 0x0A && length >= 4 && length <= data.Length;
    }

    private static Dictionary<int, string> Merge(IEnumerable<Dictionary<int, string>> sources)
    {
        var merged = new Dictionary<int, string>();
        foreach (var source in sources)
            AddMissing(merged, source);
        return merged;
    }

    private static void AddMissing(Dictionary<int, string> target, Dictionary<int, string> source)
    {
        foreach (var (id, text) in source)
            target.TryAdd(id, text);
    }
}
