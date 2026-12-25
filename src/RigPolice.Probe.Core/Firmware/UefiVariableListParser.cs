using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace RigPolice.Probe.Core.Firmware;

/// <summary>Parses the VARIABLE_NAME_AND_VALUE list returned by NtEnumerateSystemEnvironmentValuesEx.</summary>
public static class UefiVariableListParser
{
    // NextEntryOffset, ValueOffset, ValueLength, Attributes (4 bytes each), then VendorGuid (16 bytes).
    private const int HeaderSize = 32;

    public static IReadOnlyList<UefiVariable> Parse(ReadOnlySpan<byte> buffer)
    {
        var variables = new List<UefiVariable>();

        while (!buffer.IsEmpty)
        {
            if (buffer.Length < HeaderSize)
                throw new InvalidDataException("Truncated UEFI variable header.");

            var next = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
            var valueOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer[4..]);
            var valueLength = BinaryPrimitives.ReadUInt32LittleEndian(buffer[8..]);
            var attributes = BinaryPrimitives.ReadUInt32LittleEndian(buffer[12..]);
            var vendorGuid = new Guid(buffer.Slice(16, 16));

            if (next != 0 && (next < HeaderSize || next > buffer.Length))
                throw new InvalidDataException("UEFI variable entry points outside the buffer.");

            var entry = next == 0 ? buffer : buffer[..(int)next];
            if (valueOffset < HeaderSize || (ulong)valueOffset + valueLength > (ulong)entry.Length)
                throw new InvalidDataException("UEFI variable value lies outside its entry.");

            variables.Add(new UefiVariable(
                ReadName(entry[HeaderSize..(int)valueOffset]),
                vendorGuid,
                (UefiVariableAttributes)attributes,
                entry.Slice((int)valueOffset, (int)valueLength).ToArray()));

            if (next == 0)
                break;

            buffer = buffer[(int)next..];
        }

        return variables;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        var characters = MemoryMarshal.Cast<byte, char>(bytes);
        var end = characters.IndexOf('\0');
        if (end < 0)
            throw new InvalidDataException("UEFI variable name is not terminated.");

        return new string(characters[..end]);
    }
}
