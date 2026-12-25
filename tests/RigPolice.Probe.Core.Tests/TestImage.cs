using System.Buffers.Binary;
using System.Text;
using SharpCompress.Compressors.LZMA;

namespace RigPolice.Probe.Core.Tests;

/// <summary>Builds a tiny BIOS image, so that tests need no vendor files.</summary>
internal static class TestImage
{
    public static readonly Guid CpuSetupGuid = Guid.Parse("b08f97ff-e6e8-4193-a997-5e9e9b0adb32");
    private static readonly Guid Ffs2 = Guid.Parse("8c8ce578-8a3d-4f1c-9935-896185c32dd3");
    private static readonly Guid Lzma = Guid.Parse("ee4e5898-3914-4259-9d6e-dc7bd79403cf");

    private static readonly string[] Texts =
        ["Setup", "Overclocking", "CPU AC Loadline", "Sets the AC loadline.", "Hyper-Threading", "Disabled", "Enabled", "Offset", "Lock"];

    /// <summary>A volume whose only file holds an LZMA section with a nested volume, as real images do.</summary>
    public static byte[] Create(bool compress = true)
    {
        byte[] sections = [.. Section(0x18, "AMI\01.C0\008/25/2026\0"u8.ToArray()), .. Section(0x10, [.. Forms(), .. Strings()])];
        var inner = Section(0x17, Volume(sections));
        return Volume(compress ? LzmaSection(inner) : inner);
    }

    public static byte[] Volume(byte[] sections)
    {
        var fileSize = 24 + sections.Length;
        var volume = new byte[56 + Align(fileSize, 8) + 32];
        volume.AsSpan(56).Fill(0xFF);

        Ffs2.TryWriteBytes(volume.AsSpan(16));
        BinaryPrimitives.WriteUInt64LittleEndian(volume.AsSpan(32), (ulong)volume.Length);
        "_FVH"u8.CopyTo(volume.AsSpan(40));
        BinaryPrimitives.WriteUInt16LittleEndian(volume.AsSpan(48), 56);
        ushort sum = 0;
        for (var i = 0; i < 56; i += 2)
            sum += BinaryPrimitives.ReadUInt16LittleEndian(volume.AsSpan(i));
        BinaryPrimitives.WriteUInt16LittleEndian(volume.AsSpan(50), (ushort)-sum);

        var file = volume.AsSpan(56);
        file[..24].Clear();
        file[18] = 0x07; // Driver.
        WriteUInt24(file[20..], fileSize);
        sections.CopyTo(file[24..]);
        return volume;
    }

    public static byte[] Section(byte type, byte[] body)
    {
        var section = new byte[Align(4 + body.Length, 4)];
        WriteUInt24(section, 4 + body.Length);
        section[3] = type;
        body.CopyTo(section, 4);
        return section;
    }

    private static byte[] LzmaSection(byte[] data)
    {
        var packed = new MemoryStream();
        byte[] properties;
        using (var lzma = LzmaStream.Create(LzmaEncoderProperties.Default, false, packed))
        {
            lzma.Write(data);
            properties = lzma.Properties;
        }

        byte[] body =
        [
            .. Lzma.ToByteArray(), 24, 0, 1, 0, // Data offset counted from the section header; attributes.
            .. properties, .. BitConverter.GetBytes((long)data.Length), .. packed.ToArray(),
        ];
        return Section(0x02, body);
    }

    private static byte[] Forms()
    {
        byte[] opcodes =
        [
            .. Op(0x0E, true, [.. Guid.NewGuid().ToByteArray(), .. U16(1), .. U16(0), 0]),
            .. Op(0x24, false, [.. CpuSetupGuid.ToByteArray(), .. U16(1), .. U16(8), .. "CpuSetup\0"u8]),
            .. Op(0x01, true, [.. U16(10), .. U16(1)]),
            .. Op(0x0F, false, [.. Question(2, 0, 0, 0), .. U16(20)]),
            .. Op(0x29, false, []),
            .. Op(0x01, true, [.. U16(20), .. U16(2)]),
            .. Op(0x07, true, [.. Question(3, 4, 1, 2), 0x11, .. new byte[6]]), // 16-bit unsigned.
            .. Op(0x29, false, []),
            .. Op(0x05, true, [.. Question(5, 0, 1, 4), 0x10, .. new byte[3]]),
            .. Op(0x09, false, [.. U16(6), 0, 0, 0]),
            .. Op(0x09, false, [.. U16(7), 0, 0, 1]),
            .. Op(0x29, false, []),
            .. Op(0x07, true, [.. Question(8, 0, 1, 5), 0x00, .. new byte[3]]), // 8-bit signed.
            .. Op(0x29, false, []),
            .. Op(0x06, false, [.. Question(9, 0, 1, 6), 0]),
            .. Op(0x07, false, [.. Question(0, 0, 1, 7), 0x10, .. new byte[3]]), // No name.
            .. Op(0x29, false, []),
            .. Op(0x29, false, []),
        ];
        return Package(0x02, opcodes);
    }

    private static byte[] Strings()
    {
        var blocks = Texts.SelectMany(t => (byte[])[0x14, .. Encoding.Unicode.GetBytes(t + "\0")]);
        const int headerSize = 52;
        return Package(0x04,
            [.. BitConverter.GetBytes(headerSize), .. BitConverter.GetBytes(headerSize), .. new byte[34], .. "en-US\0"u8, .. blocks, 0]);
    }

    private static byte[] Question(ushort prompt, ushort help, ushort store, ushort offset) =>
        [.. U16(prompt), .. U16(help), .. U16(99), .. U16(store), .. U16(offset), 0];

    private static byte[] Op(byte opcode, bool scope, byte[] body) =>
        [opcode, (byte)((body.Length + 2) | (scope ? 0x80 : 0)), .. body];

    private static byte[] Package(byte type, byte[] body)
    {
        byte[] package = [0, 0, 0, type, .. body];
        WriteUInt24(package, package.Length);
        return package;
    }

    private static byte[] U16(ushort value) => BitConverter.GetBytes(value);

    private static int Align(int value, int alignment) => (value + alignment - 1) & -alignment;

    private static void WriteUInt24(Span<byte> target, int value)
    {
        target[0] = (byte)value;
        target[1] = (byte)(value >> 8);
        target[2] = (byte)(value >> 16);
    }
}
