using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Tests;

public class ConfiguredValueTests
{
    [Theory]
    [InlineData("AC Loadline", "AC Loadline defined in 1/100 mOhms.", 50, "0.50 mΩ")]
    [InlineData("DC Loadline", "DC Loadline defined in 1/100 mOhms.", 110, "1.10 mΩ")]
    [InlineData("IA VR Current Limit", "The value is represented in 1/4 A increments.", 400, "100 A")]
    [InlineData("GT VR Current Limit", "The value is represented in 1/8 A increments.", 401, "50.125 A")]
    [InlineData("VR Voltage Limit", "Range is 0 - 7999mV.", 1450, "1.450 V")]
    [InlineData("VR Current Limit", "Limit. 0 means AUTO.", 0, "Auto")]
    [InlineData("Other", "0 = AUTO/HW default.", 0, "Auto")]
    [InlineData("CPU Current Limit(A)", "", 400, "400 A")]
    [InlineData("PPT Limit [mW]", "", 125000, "125 W")]
    [InlineData("PPT Limit [W]", "", 125, "125 W")]
    [InlineData("EDC Limit [mA]", "", 100500, "100.5 A")]
    [InlineData("Offset (mV)", "", -50, "-0.050 V")]
    public void Uses_the_entry_units_not_a_board_or_address(string name, string help, int raw, string display)
    {
        var configured = ConfiguredValue.From(name, help, BiosSettingKind.Number, raw, null);

        Assert.Equal(display, configured?.Display);
        Assert.Contains(configured!.Source, help.Length == 0 ? name : help);
    }

    [Theory]
    [InlineData("CPU AC LOADLINE", "", 50)]
    [InlineData("AC Loadline", "AC Loadline in mOhms. Range is 0-20.00.", 50)]
    [InlineData("VR Voltage Limit", "Range is 0 - 7.999V.", 1450)]
    [InlineData("VR Voltage Limit", "Range is 0 - 7999mV.", 8000)]
    [InlineData("Current (A)", "The value is represented in 1/4 A increments.", 400)]
    [InlineData("Current", "IA represented in 1/4 A increments. GT represented in 1/8 A increments.", 400)]
    [InlineData("Limit [W]", "", 0)]
    [InlineData("Limit", "1.0 = AUTO.", 0)]
    [InlineData("Limit", "0 = AUTO only in manual mode.", 0)]
    public void Leaves_unclear_or_inconsistent_values_raw(string name, string help, int raw) =>
        Assert.Null(ConfiguredValue.From(name, help, BiosSettingKind.Number, raw, null));

    [Fact]
    public void Preserves_menu_choices_and_labels()
    {
        Assert.Null(ConfiguredValue.From("Limit [W]", "", BiosSettingKind.Choice, 1, null));
        Assert.Null(ConfiguredValue.From("Limit [W]", "", BiosSettingKind.Number, 1, "Auto"));
    }
}
