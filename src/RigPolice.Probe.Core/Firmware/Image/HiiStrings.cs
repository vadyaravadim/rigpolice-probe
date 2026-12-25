using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace RigPolice.Probe.Core.Firmware.Image;

/// <summary>Reads an HII string package (UEFI specification, "String Package").</summary>
internal static class HiiStrings
{
    public static Dictionary<int, string> Read(ReadOnlySpan<byte> package)
    {
        var texts = new Dictionary<int, string>();
        var start = BinaryPrimitives.ReadUInt32LittleEndian(package[8..]);
        if (start >= package.Length)
            return texts;

        var data = package[(int)start..];
        var id = 1; // Numbers are implicit: each text takes the next one.

        while (!data.IsEmpty)
        {
            var block = data[0];
            var hasFont = block is 0x15 or 0x17;

            switch (block)
            {
                case 0x14 or 0x15: // One text.
                    data = data[Math.Min(hasFont ? 2 : 1, data.Length)..];
                    if (!TryReadText(ref data, out var text))
                        return texts;
                    texts[id++] = text;
                    break;

                case 0x16 or 0x17: // Several texts.
                    var countOffset = hasFont ? 2 : 1;
                    if (data.Length < countOffset + 2)
                        return texts;
                    var count = BinaryPrimitives.ReadUInt16LittleEndian(data[countOffset..]);
                    data = data[(countOffset + 2)..];
                    for (var i = 0; i < count; i++)
                    {
                        if (!TryReadText(ref data, out var item))
                            return texts;
                        texts[id++] = item;
                    }
                    break;

                case 0x20 when data.Length >= 3: // Copy of an earlier text.
                    texts[id++] = texts.GetValueOrDefault(BinaryPrimitives.ReadUInt16LittleEndian(data[1..]), "");
                    data = data[3..];
                    break;

                case 0x21 when data.Length >= 3: // Skip up to 65535 numbers.
                    id += BinaryPrimitives.ReadUInt16LittleEndian(data[1..]);
                    data = data[3..];
                    break;

                case 0x22 when data.Length >= 2: // Skip up to 255 numbers.
                    id += data[1];
                    data = data[2..];
                    break;

                case 0x30 when data.Length >= 3 && data[2] is >= 3 and var size && size <= data.Length:
                    data = data[size..];
                    break;

                case 0x31 when data.Length >= 4
                               && BinaryPrimitives.ReadUInt16LittleEndian(data[2..]) is >= 4 and var size
                               && size <= data.Length:
                    data = data[size..];
                    break;

                case 0x32 or 0x40 when data.Length >= 6
                                       && BinaryPrimitives.ReadUInt32LittleEndian(data[2..]) is >= 6 and var size
                                       && size <= data.Length:
                    data = data[(int)size..];
                    break;

                default: // The end, or a block that would make later numbers wrong.
                    return texts;
            }
        }

        return texts;
    }

    private static bool TryReadText(ref ReadOnlySpan<byte> data, out string text)
    {
        var characters = MemoryMarshal.Cast<byte, char>(data);
        var end = characters.IndexOf('\0');
        text = end >= 0 ? new string(characters[..end]) : "";
        if (end >= 0)
            data = data[((end + 1) * 2)..];
        return end >= 0;
    }
}
