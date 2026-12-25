using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;

namespace RigPolice.Probe.Core.Tests;

public class FirmwareImageTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reads_current_values(bool compress)
    {
        var image = FirmwareImage.Parse(TestImage.Create(compress));
        var values = Values(image, [0, 0, 0x90, 0x01, 1, 0xFB, 1, 0]);

        Assert.Empty(image.Warnings);
        Assert.Equal(
            [("CPU AC Loadline", 400m, null), ("Hyper-Threading", 1m, "Enabled"), ("Offset", -5m, null), ("Lock", 1m, "Enabled")],
            values.Select(v => (v.Setting.Name, v.Value, v.Label)));
    }

    [Fact]
    public void Keeps_menu_path_and_help()
    {
        var setting = FirmwareImage.Parse(TestImage.Create()).ReadSettings()[0];

        Assert.Equal(["Setup", "Overclocking"], setting.Path);
        Assert.Equal("Sets the AC loadline.", setting.Help);
    }

    [Fact]
    public void Unknown_option_has_no_label() =>
        Assert.Null(Values(FirmwareImage.Parse(TestImage.Create()), [0, 0, 0, 0, 7, 0, 0, 0])[1].Label);

    [Fact]
    public void Ignores_variable_of_another_size() =>
        Assert.Empty(Values(FirmwareImage.Parse(TestImage.Create()), new byte[9]));

    [Theory]
    [InlineData("1.C0", "08/25/2026", ImageMatch.Exact)]
    [InlineData("1.B0", "08/25/2026", ImageMatch.DateOnly)]
    [InlineData("1.C0", "01/01/2026", ImageMatch.None)]
    [InlineData("", "", ImageMatch.None)]
    public void Compares_version_and_date(string version, string date, ImageMatch expected) =>
        Assert.Equal(expected, FirmwareImage.Parse(TestImage.Create()).Compare(version, date));

    [Fact]
    public void Rejects_other_files() =>
        Assert.Throws<InvalidDataException>(() => FirmwareImage.Parse(new byte[4096]));

    [Fact]
    public void Survives_damaged_images()
    {
        var random = new Random(1);
        for (var i = 0; i < 3000; i++)
        {
            var image = TestImage.Create(compress: i % 2 == 0);
            for (var j = 0; j < 4; j++)
                image[random.Next(image.Length)] = (byte)random.Next(256);

            try
            {
                FirmwareImage.Parse(image).ReadSettings();
            }
            catch (InvalidDataException)
            {
                // The only accepted failure.
            }
        }
    }

    private static IReadOnlyList<BiosSettingValue> Values(FirmwareImage image, byte[] data) =>
        BiosSettingValue.Read(image.ReadSettings(),
            [new UefiVariable("CpuSetup", TestImage.CpuSetupGuid, UefiVariableAttributes.None, data)]);
}
