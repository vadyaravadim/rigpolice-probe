using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Tests;

public class IntelRaplTests
{
    [Theory]
    [InlineData(0xB0671, true)]
    [InlineData(0xB06A2, true)]
    [InlineData(0xB06F5, true)]
    [InlineData(0xB0771, false)]
    [InlineData(0x90672, false)]
    public void Restricts_decoding_to_supported_signatures(int signature, bool supported) =>
        Assert.Equal(supported, IntelRapl.IsRaptorLake(signature));

    [Fact]
    public void Reads_two_enabled_limits_and_the_long_window()
    {
        var limits = IntelRapl.Decode(0xA0E03, 0x000087E8_002287E8);

        Assert.Equal(new IntelRapl(253, 253, 128, true, true), limits);
    }

    [Fact]
    public void Ignores_lock_and_clamp_bits_and_keeps_disabled_values_distinct()
    {
        var limits = IntelRapl.Decode(0xA0E03, 0x800107E8_00DF83E9);

        Assert.Equal(new IntelRapl(125.125, 253, 56, true, false), limits);
    }

    [Fact]
    public void Uses_register_units_and_independent_enable_bits()
    {
        var limits = IntelRapl.Decode(0x80E02, 0x000080FA_00100190);

        Assert.Equal(new IntelRapl(100, 62.5, 1, false, true), limits);
    }

    [Fact]
    public void Missing_driver_output_does_not_mean_zero_watts()
    {
        Assert.Null(IntelRapl.Decode(0, 0x000087E8_002287E8));
        Assert.Null(IntelRapl.Decode(0xA0E03, 0));
    }
}
