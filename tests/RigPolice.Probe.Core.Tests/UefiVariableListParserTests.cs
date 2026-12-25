using System.Buffers.Binary;
using System.Text;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Tests;

public class UefiVariableListParserTests
{
    private static readonly Guid Vendor = Guid.Parse("ec87d643-eba4-4bb5-a1e5-3f3e36b20da9");

    [Fact]
    public void Reads_every_entry()
    {
        byte[] buffer = [.. Entry("Setup", [1, 2, 3], isLast: false), .. Entry("CpuSetup", [4], isLast: true)];

        var variables = UefiVariableListParser.Parse(buffer);

        Assert.Equal(["Setup", "CpuSetup"], variables.Select(v => v.Name));
        Assert.All(variables, v => Assert.Equal(Vendor, v.VendorGuid));
        Assert.Equal([1, 2, 3], variables[0].Data.ToArray());
        Assert.Equal([4], variables[1].Data.ToArray());
        Assert.Equal((UefiVariableAttributes)7, variables[0].Attributes);
    }

    [Fact]
    public void Empty_buffer_has_no_variables() => Assert.Empty(UefiVariableListParser.Parse([]));

    [Theory]
    [InlineData(0, 8u)] // Next entry inside the current header.
    [InlineData(0, 100_000u)] // Next entry past the end.
    [InlineData(4, 4u)] // Value inside the header.
    [InlineData(8, uint.MaxValue)] // Value longer than the entry.
    public void Rejects_bad_offsets(int field, uint value)
    {
        var buffer = Entry("Setup", [1], isLast: true);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(field), value);

        Assert.Throws<InvalidDataException>(() => UefiVariableListParser.Parse(buffer));
    }

    [Fact]
    public void Rejects_truncated_header() =>
        Assert.Throws<InvalidDataException>(() => UefiVariableListParser.Parse(new byte[10]));

    [Fact]
    public void Rejects_unterminated_name()
    {
        var buffer = Entry("Setup", [1], isLast: true);
        buffer.AsSpan(32, 12).Fill(0x41);

        Assert.Throws<InvalidDataException>(() => UefiVariableListParser.Parse(buffer));
    }

    [Theory]
    [InlineData("Setup", true, true)]
    [InlineData("CpuSetup", true, false)]
    [InlineData("SetupMode", false, false)]
    [InlineData("BootOrder", false, false)]
    public void Recognizes_settings_variables(string name, bool candidate, bool main)
    {
        var variable = new UefiVariable(name, Vendor, UefiVariableAttributes.None, new byte[] { 1 });

        Assert.Equal(candidate, SetupVariables.IsCandidate(variable));
        Assert.Equal(main, SetupVariables.IsMain(variable));
    }

    private static byte[] Entry(string name, byte[] value, bool isLast)
    {
        var nameBytes = Encoding.Unicode.GetBytes(name + "\0");
        var valueOffset = 32 + nameBytes.Length;
        var entry = new byte[(valueOffset + value.Length + 3) & ~3];

        BinaryPrimitives.WriteUInt32LittleEndian(entry, isLast ? 0 : (uint)entry.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), (uint)valueOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), (uint)value.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12), 7);
        Vendor.TryWriteBytes(entry.AsSpan(16));
        nameBytes.CopyTo(entry, 32);
        value.CopyTo(entry, valueOffset);
        return entry;
    }
}
