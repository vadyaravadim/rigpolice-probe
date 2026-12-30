using System.Buffers.Binary;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Pc;

/// <summary>Reads memory modules from the SMBIOS tables (DMTF DSP0134, structure type 17).</summary>
internal static class SmbiosMemory
{
    private const uint RawSmbios = 0x52534D42; // "RSMB"
    private const byte MemoryDevice = 17;
    private const byte EndOfTable = 127;

    [SupportedOSPlatform("windows")]
    public static unsafe IReadOnlyList<MemoryModule> Read()
    {
        var size = PcNativeMethods.GetSystemFirmwareTable(RawSmbios, 0, null, 0);
        var buffer = new byte[size];
        fixed (byte* pointer = buffer)
            size = PcNativeMethods.GetSystemFirmwareTable(RawSmbios, 0, pointer, size);

        // Windows puts its own 8-byte header before the tables.
        return size > 8 && size <= buffer.Length ? Parse(buffer.AsSpan(8, (int)size - 8)) : [];
    }

    public static IReadOnlyList<MemoryModule> Parse(ReadOnlySpan<byte> tables)
    {
        var modules = new List<MemoryModule>();

        while (SmbiosStructure.TryRead(ref tables, out var data, out var texts) && data[0] != EndOfTable)
        {
            if (data[0] == MemoryDevice && ReadModule(data, texts) is { } module)
                modules.Add(module);
        }

        return modules;
    }

    private static MemoryModule? ReadModule(ReadOnlySpan<byte> data, ReadOnlySpan<byte> texts)
    {
        if (data.Length < 0x15 || ReadSizeGb(data) is not { } size)
            return null; // Empty slot.

        return new MemoryModule(
            SmbiosStructure.Text(data, 0x10, texts),
            size,
            data[0x12] switch
            {
                0x18 => "DDR3",
                0x1A => "DDR4",
                0x1E => "LPDDR4",
                0x22 => "DDR5",
                0x23 => "LPDDR5",
                _ => "Other",
            },
            SmbiosStructure.Text(data, 0x17, texts),
            SmbiosStructure.Text(data, 0x1A, texts),
            Number(data, 0x15),
            Number(data, 0x20),
            Number(data, 0x26) / 1000.0);
    }

    private static double? ReadSizeGb(ReadOnlySpan<byte> data)
    {
        const ushort unknown = 0xFFFF, extended = 0x7FFF, inKilobytes = 0x8000;
        var size = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0C..]);

        return size switch
        {
            0 or unknown => null,
            extended when data.Length >= 0x20 => (BinaryPrimitives.ReadUInt32LittleEndian(data[0x1C..]) & 0x7FFFFFFF) / 1024.0,
            >= inKilobytes => (size & 0x7FFF) / (1024.0 * 1024.0),
            _ => size / 1024.0,
        };
    }

    private static int? Number(ReadOnlySpan<byte> data, int offset) =>
        data.Length >= offset + 2 && BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]) is > 0 and < 0xFFFF and var value
            ? value
            : null;
}
