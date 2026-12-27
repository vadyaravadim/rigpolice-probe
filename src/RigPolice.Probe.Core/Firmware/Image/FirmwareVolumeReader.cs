using System.Buffers.Binary;
using SharpCompress.Compressors.LZMA;

namespace RigPolice.Probe.Core.Firmware.Image;

/// <summary>
/// Unpacks firmware volumes into files and sections (UEFI PI specification, volume 3).
/// Images are untrusted input: every size is checked and total decompression is capped.
/// </summary>
internal sealed class FirmwareVolumeReader
{
    private const int MaxDepth = 16;
    private const long MaxDecompressedBytes = 512L * 1024 * 1024;
    private const int SignatureOffset = 40;
    private const int MinVolumeHeader = 56;

    private const byte SectionCompression = 0x01;
    private const byte SectionGuidDefined = 0x02;
    private const byte SectionVolumeImage = 0x17;
    private const byte FileTypeRaw = 0x01;
    private const byte FileTypePad = 0xF0;

    private static readonly Guid LzmaSection = new("ee4e5898-3914-4259-9d6e-dc7bd79403cf");

    // Other volumes, such as the variable store, share the header but not the file layout.
    private static readonly HashSet<Guid> FileSystems =
    [
        new("7a9354d9-0468-444a-81ce-0bf617d890df"),
        new("8c8ce578-8a3d-4f1c-9935-896185c32dd3"),
        new("5473c07a-3dcb-4dca-bd6f-1e9689e7349a"),
    ];

    private readonly List<FirmwareFile> _files = [];
    private readonly HashSet<ReadOnlyMemory<byte>> _readVolumes = [];
    private readonly List<string> _warnings = [];
    private long _budget = MaxDecompressedBytes;

    public static FirmwareImage Read(ReadOnlyMemory<byte> image)
    {
        var reader = new FirmwareVolumeReader();
        reader.ReadVolumes(image, 0);

        if (reader._files.Count == 0)
            throw new InvalidDataException("No UEFI firmware volume found in the file.");

        var warnings = reader._warnings.CountBy(text => text).Select(w => $"{w.Key} (x{w.Value})");
        return new FirmwareImage(reader._files, [.. warnings]);
    }

    private void ReadVolumes(ReadOnlyMemory<byte> data, int depth)
    {
        if (depth > MaxDepth)
        {
            _warnings.Add("Firmware volumes are nested too deeply; some were skipped.");
            return;
        }

        var position = 0;
        while (data.Span[position..].IndexOf("_FVH"u8) is var found and >= 0)
        {
            var start = position + found - SignatureOffset;
            position += found + 4;

            if (start >= 0 && TryReadVolumeHeader(data.Span[start..], out var headerSize, out var volumeSize) &&
                _readVolumes.Add(data.Slice(start, volumeSize)))
                ReadFiles(data.Slice(start + headerSize, volumeSize - headerSize), depth);
        }
    }

    private static bool TryReadVolumeHeader(ReadOnlySpan<byte> data, out int headerSize, out int volumeSize)
    {
        headerSize = volumeSize = 0;
        if (data.Length < MinVolumeHeader || !FileSystems.Contains(new Guid(data.Slice(16, 16))))
            return false;

        var size = BinaryPrimitives.ReadUInt64LittleEndian(data[32..]);
        headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data[48..]);
        if (size > (ulong)data.Length || headerSize < MinVolumeHeader || headerSize % 2 != 0 || (ulong)headerSize > size)
            return false;

        volumeSize = (int)size;

        ushort checksum = 0;
        for (var i = 0; i < headerSize; i += 2)
            checksum += BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);

        return checksum == 0;
    }

    private void ReadFiles(ReadOnlyMemory<byte> volume, int depth)
    {
        var position = 0;
        while (volume.Length - position >= 24 && !IsPadding(volume.Span[position..]))
        {
            var header = volume.Span[position..];
            var type = header[18];
            var isLarge = (header[19] & 0x01) != 0 && header.Length >= 32;
            var bodyOffset = isLarge ? 32 : 24;
            var size = isLarge ? BinaryPrimitives.ReadUInt64LittleEndian(header[24..]) : ReadUInt24(header[20..]);

            if (size < (ulong)bodyOffset || size > (ulong)header.Length)
            {
                _warnings.Add("Damaged file header; the rest of its volume was skipped.");
                return;
            }

            if (type is not (FileTypeRaw or FileTypePad))
            {
                var sections = new List<ReadOnlyMemory<byte>>();
                ReadSections(volume.Slice(position + bodyOffset, (int)size - bodyOffset), sections, depth);
                _files.Add(new FirmwareFile(sections));
            }

            position = Align(position + (int)size, 8);
        }
    }

    private void ReadSections(ReadOnlyMemory<byte> data, List<ReadOnlyMemory<byte>> sections, int depth)
    {
        if (depth > MaxDepth)
        {
            _warnings.Add("Sections are nested too deeply; some were skipped.");
            return;
        }

        var position = 0;
        while (data.Length - position >= 4 && !IsPadding(data.Span[position..]))
        {
            var header = data.Span[position..];
            var isLarge = ReadUInt24(header) == 0xFFFFFF && header.Length >= 8;
            var bodyOffset = isLarge ? 8 : 4;
            var size = isLarge ? BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) : ReadUInt24(header);

            if (size < bodyOffset || size > header.Length)
            {
                _warnings.Add("Damaged section header; the rest of its file was skipped.");
                return;
            }

            var body = data.Slice(position + bodyOffset, (int)size - bodyOffset);
            switch (header[3])
            {
                case SectionVolumeImage:
                    ReadVolumes(body, depth + 1);
                    break;
                case SectionGuidDefined:
                    ReadSections(UnwrapGuidDefined(body), sections, depth + 1);
                    break;
                case SectionCompression:
                    ReadSections(UnwrapCompression(body), sections, depth + 1);
                    break;
                default:
                    sections.Add(body);
                    break;
            }

            position = Align(position + (int)size, 4);
        }
    }

    private ReadOnlyMemory<byte> UnwrapGuidDefined(ReadOnlyMemory<byte> body)
    {
        // The stored offset counts from the section header, which is already stripped.
        var dataOffset = body.Length >= 20 ? BinaryPrimitives.ReadUInt16LittleEndian(body.Span[16..]) - 4 : -1;
        if (dataOffset < 20 || dataOffset > body.Length)
        {
            _warnings.Add("Damaged GUID-defined section was skipped.");
            return default;
        }

        var payload = body[dataOffset..];
        var guid = new Guid(body.Span[..16]);
        if (guid == LzmaSection)
            return DecompressLzma(payload);

        var needsProcessing = (body.Span[18] & 0x01) != 0;
        if (!needsProcessing)
            return payload;

        _warnings.Add($"Section with unknown encoding {guid} was skipped.");
        return default;
    }

    private ReadOnlyMemory<byte> UnwrapCompression(ReadOnlyMemory<byte> body)
    {
        // The unpacked size (4 bytes) and the compression type come first.
        var type = body.Length >= 5 ? body.Span[4] : -1;
        if (type == 0)
            return body[5..];

        if (type != 1)
        {
            _warnings.Add("Section with unknown compression was skipped.");
            return default;
        }

        try
        {
            var unpacked = EfiDecompressor.Decompress(body.Span[5..], _budget);
            _budget -= unpacked.Length;
            return unpacked;
        }
        catch (InvalidDataException exception)
        {
            _warnings.Add(exception.Message);
            return default;
        }
    }

    private ReadOnlyMemory<byte> DecompressLzma(ReadOnlyMemory<byte> payload)
    {
        // 5 bytes of LZMA properties, then the unpacked size as a 64-bit integer.
        const int headerSize = 13;
        var size = payload.Length > headerSize ? BinaryPrimitives.ReadInt64LittleEndian(payload.Span[5..]) : -1;
        if (size <= 0 || size > _budget)
        {
            _warnings.Add("LZMA section with an unreasonable size was skipped.");
            return default;
        }

        try
        {
            var packed = payload[headerSize..].ToArray();
            var unpacked = new byte[size];
            using var stream = LzmaStream.Create(
                payload[..5].ToArray(), new MemoryStream(packed), packed.Length, size);
            stream.ReadExactly(unpacked);
            _budget -= size;
            return unpacked;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _warnings.Add($"LZMA section did not decompress: {exception.Message}");
            return default;
        }
    }

    private static bool IsPadding(ReadOnlySpan<byte> data) =>
        data[0] is 0x00 or 0xFF && data.IndexOfAnyExcept(data[0]) < 0;

    private static uint ReadUInt24(ReadOnlySpan<byte> data) => (uint)(data[0] | data[1] << 8 | data[2] << 16);

    private static int Align(int value, int alignment) => (value + alignment - 1) & -alignment;
}
