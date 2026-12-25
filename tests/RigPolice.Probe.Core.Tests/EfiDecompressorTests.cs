using RigPolice.Probe.Core.Firmware.Image;

namespace RigPolice.Probe.Core.Tests;

public class EfiDecompressorTests
{
    [Fact]
    public void Unpacks_literals_and_repeats()
    {
        // Two symbols: 0 = the letter A, 1 = "repeat 4 bytes". One distance: 1.
        var packed = Pack(
            "0000000000000010", // Symbols in the block: 2.
            "00100", "000", "000", "001", "00", "001", // Extra table: symbols 2 and 3, one bit each.
            "100000010", // Character table: 258 entries.
            "0", "000101101", "1", // 65 unused, then A.
            "0", "010101011", "1", // 191 unused, then the repeat code.
            "0000", "0000", // Distance table: only symbol 0.
            "0", "1");

        Assert.Equal("AAAAA"u8.ToArray(), EfiDecompressor.Decompress(Stream(packed, 5), 100));
    }

    [Fact]
    public void Rejects_oversized_output() =>
        Assert.Throws<InvalidDataException>(() => EfiDecompressor.Decompress(Stream([0], 101), 100));

    [Fact]
    public void Survives_random_data()
    {
        var random = new Random(1);
        for (var i = 0; i < 20_000; i++)
        {
            var packed = new byte[random.Next(200)];
            random.NextBytes(packed);
            try
            {
                EfiDecompressor.Decompress(Stream(packed, 1000), 1000);
            }
            catch (InvalidDataException)
            {
                // The only accepted failure.
            }
        }
    }

    private static byte[] Stream(byte[] packed, int size) =>
        [.. BitConverter.GetBytes(packed.Length), .. BitConverter.GetBytes(size), .. packed];

    private static byte[] Pack(params string[] bits) =>
        [.. string.Concat(bits).Chunk(8).Select(b => Convert.ToByte(new string(b).PadRight(8, '0'), 2))];
}
