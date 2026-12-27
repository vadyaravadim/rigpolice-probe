using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;
using RigPolice.Probe.Core.Snapshots;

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
    public void Keeps_static_defaults_separate_from_configured_values_and_skips_expressions()
    {
        var image = FirmwareImage.Parse(TestImage.Create());
        var values = Values(image, new byte[8]);
        var snapshot = Snapshot.Create(new BoardInfo("MSI", "Board", "1", null), values);
        var path = Path.GetTempFileName();
        try
        {
            snapshot.Save(path);
            var settings = Snapshot.Load(path).Settings!;

            Assert.All(settings, s => Assert.Equal(0m, s.Value));
            Assert.Equal(new FirmwareDefault(300, null), settings[0].Default);
            Assert.Equal(new FirmwareDefault(110, null), settings[0].ManufacturingDefault);
            Assert.Equal(new FirmwareDefault(1, "Enabled"), settings[1].Default);
            Assert.Equal(new FirmwareDefault(0, "Disabled"), settings[1].ManufacturingDefault);
            Assert.Equal(new FirmwareDefault(-7, null), settings[2].Default);
            Assert.Null(settings[2].ManufacturingDefault);
            Assert.Equal(new FirmwareDefault(1, "Enabled"), settings[3].Default);
            Assert.Null(settings[3].ManufacturingDefault);
        }
        finally
        {
            File.Delete(path);
        }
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
    public void Compares_only_static_defaults_in_two_images_in_argument_order()
    {
        var before = Path.GetTempFileName();
        var after = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(before, TestImage.Create(TestImage.Smbios("Board", "1.C0"), 110, 50));
            File.WriteAllBytes(after, TestImage.Create(TestImage.Smbios("Board", "1.B0"), 80, 60, compress: false));
            using var output = new StringWriter();
            using var errors = new StringWriter();

            var result = BiosCommands.Diff(before, after, output, errors);

            Assert.Equal(0, result);
            Assert.Empty(errors.ToString());
            var report = output.ToString();
            Assert.Contains("Board (SMBIOS): Vendor Board", report);
            Assert.Contains($"Before: {before} (SMBIOS 1.C0, 08/25/2026)", report);
            Assert.Contains($"After:  {after} (SMBIOS 1.B0, 08/25/2026)", report);
            Assert.Contains("Compared: 4 standard, 2 manufacturing defaults.", report);
            Assert.Contains("Changed settings: 1", report);
            Assert.Contains("[High] Setup > Overclocking > CPU AC Loadline", report);
            Assert.Contains("Default: 110 -> 80", report);
            Assert.Contains("Manufacturing default: 50 -> 60", report);
            Assert.DoesNotContain("Configured:", report);
        }
        finally
        {
            File.Delete(before);
            File.Delete(after);
        }
    }

    [Fact]
    public void Reports_a_renamed_alias_and_an_added_menu_without_double_counting_the_default()
    {
        var image = FirmwareImage.Parse(TestImage.Create());
        var board = image.ReadBoard();
        var control = image.ReadSettings()[1] with
        {
            Name = "Pre-boot", Path = ["Setup", "Chipset"], DefaultValue = 1,
            Options = [new("Disabled", 0), new("Enabled", 1)]
        };
        var alias = control with { Path = ["Setup", "CPU"], Help = "Enable IOMMU" };
        var memory = control with { Name = "Memory Extension", Location = control.Location with { Offset = 5 } };
        var updated = control with
        {
            Location = control.Location with { Offset = 7 }, DefaultValue = 2,
            Options = [.. control.Options, new("Auto", 2)]
        };
        var renamed = updated with
        {
            Name = "IOMMU Control", Path = alias.Path, Help = "Supports more graphics cards",
            Options = [.. control.Options, new("Compatible Mode", 2)]
        };
        var efficiency = memory with { Name = "High Efficiency Mode", Path = ["Setup", "DRAM"] };

        var result = FirmwareImageDiff.CompareSettings(board, board with { BiosVersion = "1.D0" },
            [alias, control, memory], [renamed, updated, efficiency, memory]);

        Assert.Equal((2, 2, 0, 1), (result.StandardCompared, result.ManufacturingCompared, result.Uncertain, result.Unmatched));
        Assert.Equal("Auto", Assert.Single(result.Changes).Default!.After.Label);
        Assert.Equal(efficiency, Assert.Single(result.Menu.Added));
        Assert.Empty(result.Menu.Removed);
        var pair = Assert.Single(result.Menu.Renamed);
        Assert.Equal(new MenuPair(alias, renamed), pair);
        Assert.Equal(pair, Assert.Single(result.Menu.ChangedHelp));
        Assert.Equal(2, result.Menu.ChangedOptions.Count);
        Assert.Equal(3, result.Menu.Aliases.Count);
        using var output = new StringWriter();
        BiosCommands.PrintMenu(output, result.Menu);
        var report = output.ToString();
        Assert.Contains("Setup > CPU > Pre-boot -> IOMMU Control", report);
        Assert.Contains("+ Compatible Mode (2)", report);
        Assert.Contains("+ Supports more graphics cards", report);
        Assert.Contains("After CpuSetup+5", report);
        Assert.Contains("+ Setup > DRAM > High Efficiency Mode", report);
    }

    [Fact]
    public void Does_not_infer_renames_from_addresses_or_ambiguous_help()
    {
        var image = FirmwareImage.Parse(TestImage.Create());
        var board = image.ReadBoard();
        var mode = image.ReadSettings()[1];
        var old = mode with { Name = "Old", Location = mode.Location with { Offset = 1 } };
        var first = old with { Name = "First" };
        var legacy = old with { Name = "Legacy", Help = "Common", Location = mode.Location with { Offset = 2 } };
        var second = legacy with { Name = "Second" };
        var third = legacy with { Name = "Third", Location = mode.Location with { Offset = 3 } };

        var result = FirmwareImageDiff.CompareSettings(board, board,
            [mode, old, legacy], [mode with { Options = [.. mode.Options.Reverse()] }, first, second, third]);

        Assert.Empty(result.Menu.Renamed);
        Assert.Equal([old, legacy], result.Menu.Removed);
        Assert.Equal([first, second, third], result.Menu.Added);
        Assert.Empty(result.Menu.ChangedOptions);
        Assert.Empty(result.Menu.Aliases);
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void Tracks_a_unique_rename_by_help_but_keeps_equal_paths_with_duplicate_names_uncertain()
    {
        var image = FirmwareImage.Parse(TestImage.Create());
        var board = image.ReadBoard();
        var settings = image.ReadSettings();
        var mode = settings[1];
        var repeated = mode with { Location = mode.Location with { Offset = 6 } };
        var renamed = settings[0] with { Name = "New loadline", Location = settings[0].Location with { Offset = 0 } };

        var result = FirmwareImageDiff.CompareSettings(board, board, [settings[0], mode, repeated], [renamed, mode]);

        Assert.Equal(new MenuPair(settings[0], renamed), Assert.Single(result.Menu.Renamed));
        Assert.Equal(3, result.Uncertain);
        Assert.Equal(0, result.Unmatched);
        Assert.Empty(result.Changes);
    }

    [Theory]
    [InlineData("Other", "Different boards")]
    [InlineData("Default string", "Incomplete SMBIOS")]
    public void Rejects_a_different_or_placeholder_board(string model, string message)
    {
        var before = FirmwareImage.Parse(TestImage.Create());
        var after = FirmwareImage.Parse(TestImage.Create(TestImage.Smbios(model, "1.B0"), 80, 60));

        var error = Assert.Throws<InvalidDataException>(() => FirmwareImageDiff.Compare(before, after));

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Rejects_missing_or_conflicting_image_identity()
    {
        var board = TestImage.Smbios("Board", "1.C0");
        var missing = FirmwareImage.Parse(TestImage.Create(board[..30], 80, 60));
        var ambiguous = FirmwareImage.Parse(TestImage.Create([.. board, .. TestImage.Smbios("Other", "1.C0")], 80, 60));

        Assert.Contains("Cannot identify", Assert.Throws<InvalidDataException>(() => missing.ReadBoard()).Message);
        Assert.Contains("Conflicting", Assert.Throws<InvalidDataException>(() => ambiguous.ReadBoard()).Message);
    }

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
