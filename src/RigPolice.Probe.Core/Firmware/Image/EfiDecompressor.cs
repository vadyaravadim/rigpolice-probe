using System.Buffers.Binary;

namespace RigPolice.Probe.Core.Firmware.Image;

/// <summary>
/// Unpacks the standard UEFI compression: LZ77 with Huffman codes
/// (UEFI specification, "Compression Algorithm Specification").
/// </summary>
internal ref struct EfiDecompressor
{
    private const int MaxCodeLength = 16;
    private const int CharacterCount = 510;
    private const int ExtraCount = 19;
    private const int PositionCount = 31;

    private readonly ReadOnlySpan<byte> _data;
    private int _bit;

    private EfiDecompressor(ReadOnlySpan<byte> data) => _data = data;

    /// <exception cref="InvalidDataException">The stream is damaged or larger than allowed.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> source, long maxSize)
    {
        if (source.Length < 8)
            throw new InvalidDataException("Truncated EFI compression header.");

        var packedSize = BinaryPrimitives.ReadUInt32LittleEndian(source);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        if (packedSize > source.Length - 8 || size > maxSize || size > int.MaxValue)
            throw new InvalidDataException("Unreasonable EFI compression size.");

        return new EfiDecompressor(source.Slice(8, (int)packedSize)).Read((int)size);
    }

    private byte[] Read(int size)
    {
        var output = new byte[size];
        var length = 0;
        var symbolsLeft = 0;
        HuffmanTable characters = default, positions = default;

        while (length < size)
        {
            if (symbolsLeft == 0)
            {
                symbolsLeft = ReadBits(16);
                if (symbolsLeft == 0)
                    throw Damaged();
                characters = ReadCharacterTable(ReadTable(ExtraCount, sizeBits: 5, zeroRunAt: 3));
                positions = ReadTable(PositionCount, sizeBits: 4, zeroRunAt: -1);
            }

            symbolsLeft--;
            var symbol = ReadSymbol(characters);
            if (symbol < 256)
            {
                output[length++] = (byte)symbol;
                continue;
            }

            // Codes from 256 up mean "repeat 3 or more earlier bytes".
            var count = symbol - 253;
            var slot = ReadSymbol(positions);
            var distance = 1 + (slot <= 1 ? slot : (1 << (slot - 1)) + ReadBits(slot - 1));
            if (distance <= 0 || distance > length || count > size - length)
                throw Damaged();

            for (; count > 0; count--, length++)
                output[length] = output[length - distance];
        }

        return output;
    }

    private HuffmanTable ReadTable(int symbolCount, int sizeBits, int zeroRunAt)
    {
        var used = ReadBits(sizeBits);
        if (used == 0)
            return HuffmanTable.Single(ReadBits(sizeBits), symbolCount);
        if (used > symbolCount)
            throw Damaged();

        var lengths = new byte[symbolCount];
        for (var i = 0; i < used;)
        {
            var length = ReadBits(3);
            if (length == 7)
                while (ReadBits(1) == 1)
                    if (++length > MaxCodeLength)
                        throw Damaged();

            lengths[i++] = (byte)length;
            if (i == zeroRunAt)
                i += ReadBits(2);
        }

        return new HuffmanTable(lengths);
    }

    private HuffmanTable ReadCharacterTable(HuffmanTable extra)
    {
        const int sizeBits = 9;
        var used = ReadBits(sizeBits);
        if (used == 0)
            return HuffmanTable.Single(ReadBits(sizeBits), CharacterCount);
        if (used > CharacterCount)
            throw Damaged();

        var lengths = new byte[CharacterCount];
        for (var i = 0; i < used;)
        {
            var symbol = ReadSymbol(extra);
            switch (symbol) // The first three codes are runs of unused characters.
            {
                case 0: i++; break;
                case 1: i += ReadBits(4) + 3; break;
                case 2: i += ReadBits(sizeBits) + 20; break;
                default: lengths[i++] = (byte)(symbol - 2); break;
            }
        }

        return new HuffmanTable(lengths);
    }

    private int ReadSymbol(HuffmanTable table)
    {
        if (table.OnlySymbol is { } only)
            return only;

        // Canonical codes: codes of one length are consecutive numbers.
        int code = 0, first = 0, index = 0;
        for (var length = 1; length <= MaxCodeLength; length++)
        {
            code |= ReadBits(1);
            var count = table.Counts[length];
            if (code - first < count)
                return table.Symbols[index + code - first];

            index += count;
            first = (first + count) << 1;
            code <<= 1;
        }

        throw Damaged();
    }

    private int ReadBits(int count)
    {
        if (_bit + count > _data.Length * 8L)
            throw Damaged();

        var value = 0;
        for (; count > 0; count--, _bit++)
            value = value << 1 | _data[_bit >> 3] >> (7 - (_bit & 7)) & 1;
        return value;
    }

    private static InvalidDataException Damaged() => new("Damaged EFI compression stream.");

    private readonly struct HuffmanTable
    {
        public int? OnlySymbol { get; private init; }
        public int[] Counts { get; } = new int[MaxCodeLength + 1];
        public int[] Symbols { get; } = [];

        public HuffmanTable(byte[] lengths)
        {
            foreach (var length in lengths)
            {
                if (length > MaxCodeLength)
                    throw Damaged();
                if (length > 0)
                    Counts[length]++;
            }

            var free = 1;
            for (var length = 1; length <= MaxCodeLength; length++)
            {
                free = free * 2 - Counts[length];
                if (free < 0)
                    throw Damaged();
            }

            Symbols = [.. Enumerable.Range(0, lengths.Length).Where(s => lengths[s] > 0).OrderBy(s => lengths[s])];
        }

        public static HuffmanTable Single(int symbol, int symbolCount) =>
            symbol < symbolCount ? new HuffmanTable([]) { OnlySymbol = symbol } : throw Damaged();
    }
}
