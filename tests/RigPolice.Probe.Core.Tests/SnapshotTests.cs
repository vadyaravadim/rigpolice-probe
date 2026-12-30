using RigPolice.Probe.Cli;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public class SnapshotTests
{
    private static readonly BoardInfo Board = new("MSI", "MAG B760M MORTAR II (MS-7E13)", "1.C0", "08/25/2026");

    [Fact]
    public void Compares_package_limits_without_sensors_only_for_identified_matching_boards()
    {
        var limits = new IntelRapl(125, 253, 56, true, true);
        var before = Snapshot.Create(Board) with { IntelRapl = limits };
        var after = before with { IntelRapl = limits with { Pl1Enabled = false } };

        Assert.Equal(new IntelRaplComparison(limits, after.IntelRapl), SnapshotDiff.Compare(before, after).IntelRapl);
        Assert.True(SnapshotDiff.Compare(before, after).IntelRapl!.Changed);
        Assert.False(SnapshotDiff.Compare(before, before).IntelRapl!.Changed);
        Assert.Null(SnapshotDiff.Compare(before, Snapshot.Create(Board)).IntelRapl);
        Assert.Null(SnapshotDiff.Compare(before, after with { Board = Board with { Vendor = "Other" } }).IntelRapl);
        Assert.Null(SnapshotDiff.Compare(before, after with { Board = Board with { Model = "Other" } }).IntelRapl);
        var unknown = before with { Board = Board with { Model = null } };
        Assert.Null(SnapshotDiff.Compare(unknown, unknown).IntelRapl);
    }

    [Theory]
    [InlineData("\"settings\":[null]", "settings[0]")]
    [InlineData("\"settings\":[{\"value\":1,\"offset\":1,\"path\":[]}]", "settings[0].name")]
    [InlineData("\"settings\":[{\"value\":1,\"offset\":1,\"name\":\"X\"}]", "settings[0].path")]
    [InlineData("\"settings\":[{\"value\":1,\"offset\":1,\"name\":\"X\",\"path\":[null]}]", "settings[0].path")]
    [InlineData("\"settings\":[{\"value\":1,\"offset\":1,\"name\":\"X\",\"path\":[]}]", "settings[0].variable")]
    [InlineData("\"sensors\":[null]", "sensors[0]")]
    [InlineData("\"sensors\":[{\"min\":1,\"average\":1,\"max\":1,\"type\":\"Clock\",\"name\":\"X\",\"unit\":\"MHz\"}]", "sensors[0].device")]
    [InlineData("\"sensors\":[{\"min\":1,\"average\":1,\"max\":1,\"device\":\"X\",\"name\":\"X\",\"unit\":\"MHz\"}]", "sensors[0].type")]
    [InlineData("\"sensors\":[{\"min\":1,\"average\":1,\"max\":1,\"device\":\"X\",\"type\":\"Clock\",\"unit\":\"MHz\"}]", "sensors[0].name")]
    [InlineData("\"sensors\":[{\"min\":1,\"average\":1,\"max\":1,\"device\":\"X\",\"type\":\"Clock\",\"name\":\"X\"}]", "sensors[0].unit")]
    [InlineData("\"warnings\":[null]", "warnings[0]")]
    [InlineData("\"pc\":{\"memory\":[null]}", "pc.memory[0]")]
    [InlineData("\"pc\":{\"pcie\":[{\"generation\":1,\"lanes\":1,\"maxGeneration\":1,\"maxLanes\":1,\"name\":\"X\"}]}", "pc.pcie[0].kind")]
    [InlineData("\"pc\":{\"pcie\":[{\"generation\":1,\"lanes\":1,\"maxGeneration\":1,\"maxLanes\":1,\"kind\":\"X\"}]}", "pc.pcie[0].name")]
    [InlineData("\"pc\":{\"displays\":[{\"width\":1,\"height\":1,\"refreshRate\":1,\"maxRefreshRate\":1}]}", "pc.displays[0].name")]
    public void Names_the_missing_value_of_a_damaged_file(string part, string missing)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""{"formatVersion":1,"board":{"model":"X"},{{part}} }""");

            Assert.EndsWith($"is damaged: {missing} is missing.", Assert.Throws<InvalidDataException>(() => Snapshot.Load(path)).Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("\"settings\":[{\"name\":\"X\",\"path\":[]}]", "value")]
    [InlineData("\"settings\":[{\"name\":\"X\",\"path\":[],\"variable\":\"Setup\",\"value\":1}]", "offset")]
    [InlineData("\"sensors\":[{\"device\":\"X\",\"type\":\"Clock\",\"name\":\"X\",\"unit\":\"MHz\",\"min\":1,\"max\":1}]", "average")]
    [InlineData("\"pc\":{\"memory\":[{}]}", "sizeGb")]
    public void Refuses_a_missing_number_instead_of_reading_zero(string part, string missing)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""{"formatVersion":1,"board":{"model":"X"},{{part}} }""");

            Assert.Contains($"'{missing}'", Assert.Throws<InvalidDataException>(() => Snapshot.Load(path)).Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Omits_unavailable_package_limits()
    {
        var path = Path.GetTempFileName();
        try
        {
            Snapshot.Create(Board).Save(path);
            Assert.DoesNotContain("intelRapl", File.ReadAllText(path));
            Assert.Null(Snapshot.Load(path).IntelRapl);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Keeps_the_warnings_of_both_readings_and_omits_an_empty_list()
    {
        var path = Path.GetTempFileName();
        try
        {
            Snapshot.Create(Board, new([], ["No menu."]), 3, new([], ["No driver."])).Save(path);
            Assert.Equal(["No menu.", "No driver."], Snapshot.Load(path).Warnings);

            Snapshot.Create(Board, new([], []), 3, new([], [])).Save(path);
            Assert.DoesNotContain("warnings", File.ReadAllText(path));
            Assert.Null(Snapshot.Load(path).Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Keeps_the_real_duration_and_sample_count_next_to_the_requested_seconds()
    {
        var path = Path.GetTempFileName();
        try
        {
            Snapshot.Create(Board, seconds: 3, sensors: new([], []) { Timing = new(4.5, 3) }).Save(path);
            var snapshot = Snapshot.Load(path);
            Assert.Equal(3, snapshot.Seconds);
            Assert.Equal(new SensorTiming(4.5, 3), snapshot.Timing);

            Snapshot.Create(Board, seconds: 3, sensors: new([], [])).Save(path);
            Assert.DoesNotContain("timing", File.ReadAllText(path));
            Assert.Null(Snapshot.Load(path).Timing);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Preserves_package_limits_separately_from_sensors_in_version_one()
    {
        var path = Path.GetTempFileName();
        try
        {
            const string limits = """
                {"pl1Watts":125,"pl2Watts":253,"tauSeconds":56,"pl1Enabled":true,"pl2Enabled":false}
                """;
            File.WriteAllText(path, $$"""
                {"formatVersion":1,"board":{"model":"X"},"intelRapl":{{limits}} }
                """);

            var snapshot = Snapshot.Load(path);
            snapshot.Save(path);
            var json = File.ReadAllText(path);
            Assert.Contains("\"intelRapl\"", json);
            Assert.Contains("\"tauSeconds\": 56", json);
            Assert.Contains("\"pl2Enabled\": false", json);
            Assert.Null(snapshot.Sensors);
            Assert.Null(snapshot.Settings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("Long Duration Power Limit(W)", "Power", "CPU Package", "W")]
    [InlineData("Short Duration Power Limit(W)", "Power", "CPU Package", "W")]
    [InlineData("Power Limit 1", "Power", "CPU Package", "W")]
    [InlineData("Package Power Limit2 (Watts)", "Power", "CPU Package", "W")]
    [InlineData("PPT Limit [W]", "Power", "Package", "W")]
    [InlineData("CPU Core Voltage", "Voltage", "Core (SVI2 TFN)", "V")]
    [InlineData("CPU Vcore", "Voltage", "Core (SVI2 TFN)", "V")]
    public void Links_only_the_cpu_device_and_matching_quantity(string name, string type, string sensor, string unit)
    {
        var setting = Setting(name, 12, 100) with { Path = ["Advanced CPU Configuration"] };
        var reading = new SensorSummary("Processor", type, sensor, unit, 1, 2, 3);
        var snapshot = Create([setting],
        [
            new("Processor", "Load", "CPU Total", "%", 0, 0, 0),
            new("Processor", "Temperature", "CPU Package", "°C", 40, 45, 50),
            new("Processor", "Voltage", "Core VID", "V", 1, 1, 1),
            reading with { Device = "Other" }, reading,
        ]);

        Assert.Equal(reading, MainSensors.RelatedMeasurement(setting, snapshot));
    }

    [Fact]
    public void Does_not_substitute_vid_or_a_board_input_for_cpu_voltage_telemetry()
    {
        var setting = Setting("CPU Core Voltage", 3, 0);
        var load = new SensorSummary("Processor", "Load", "CPU Total", "%", 1, 2, 3);
        var vid = new SensorSummary("Processor", "Voltage", "CPU Core", "V", 1, 1.2, 1.4);
        var telemetry = vid with { Name = "Core (SVI2 TFN)" };

        Assert.Null(MainSensors.RelatedMeasurement(setting,
            Create([setting], [load, vid, vid with { Device = "Board", Name = "Vcore" }])));
        Assert.Null(MainSensors.RelatedMeasurement(setting, Create([setting], [load, telemetry, telemetry])));
    }

    [Fact]
    public void Omits_links_when_cpu_or_package_identity_is_ambiguous_or_unavailable()
    {
        var setting = Setting("Power Limit 1", 1, 253) with { Path = ["CPU"] };
        var cpu = new SensorSummary("Processor", "Load", "CPU Total", "%", 1, 2, 3);
        var power = new SensorSummary("Processor", "Power", "CPU Package", "W", 60, 75, 90);
        var source = Create([setting], [cpu, power]);

        Assert.Null(MainSensors.RelatedMeasurement(setting, source with { Sensors = null }));
        Assert.Null(MainSensors.RelatedMeasurement(setting, source with { Sensors = [power] }));
        Assert.Null(MainSensors.RelatedMeasurement(setting, source with { Sensors = [cpu, cpu, power] }));
        Assert.Null(MainSensors.RelatedMeasurement(setting, source with { Sensors = [cpu, power, power] }));
        Assert.Null(MainSensors.RelatedMeasurement(setting, source with { Sensors = [cpu, power with { Unit = "mW" }] }));
        Assert.Null(MainSensors.RelatedMeasurement(setting, source with { Sensors = [cpu, power with { Min = 0, Average = 0, Max = 0 }] }));
        Assert.Equal(power, MainSensors.RelatedMeasurement(setting with { Path = [], Help = "CPU power limit" }, source));
        Assert.Null(MainSensors.RelatedMeasurement(setting with { Path = ["GPU"] }, source));
        Assert.Null(MainSensors.RelatedMeasurement(setting with { Name = "Power Limit 1 Time Window" }, source));
        Assert.Null(MainSensors.RelatedMeasurement(setting with { Kind = BiosSettingKind.Choice }, source));
        Assert.Null(MainSensors.RelatedMeasurement(setting with { Name = "IA CEP" }, source));
        var replaced = source with { Sensors = [cpu with { Device = "Other" }, power with { Device = "Other" }] };
        Assert.Null(MainSensors.RelatedMeasurement(new SettingChange(setting, setting), source, replaced));
    }

    [Fact]
    public void Finds_changed_settings_once()
    {
        // Two menus show the same stored value.
        var before = Create([Setting("CPU AC LOADLINE", 306, 50), Setting("AC Loadline", 306, 50), Setting("XMP", 10, 1)]);
        var after = Create([Setting("CPU AC LOADLINE", 306, 80), Setting("AC Loadline", 306, 80), Setting("XMP", 10, 1)]);

        var change = Assert.Single(SnapshotDiff.Compare(before, after).Settings!);
        Assert.Equal(("CPU AC LOADLINE", 50, 80), (change.After.Name, change.Before.Value, change.After.Value));
    }

    [Fact]
    public void Compares_moved_settings_in_argument_order_across_versions()
    {
        var before = Create([Setting("CPU AC Loadline", 10, 80)]);
        var after = Create([Setting("Unrelated", 10, 1), Setting("CPU AC LOADLINE", 22, 110)])
            with
        { Board = Board with { BiosVersion = "1.B0" } };

        var change = Assert.Single(SnapshotDiff.Compare(before, after).Settings!);
        Assert.Equal((80m, 110m), (change.Before.Value, change.After.Value));
    }

    [Fact]
    public void Matches_repeated_names_by_full_menu_path_not_order_or_address()
    {
        var cpu = Setting("Voltage", 10, 5) with { Path = ["Setup", "CPU", "Limits"] };
        var ram = Setting("Voltage", 11, 6) with { Path = ["Setup", "RAM", "Limits"] };
        var before = Create([cpu, ram]);
        var after = Create([ram with { Offset = 10 }, cpu with { Offset = 11, Value = 7 }])
            with
        { Board = Board with { BiosVersion = "1.D0" } };

        var diff = SnapshotDiff.Compare(before, after);

        var change = Assert.Single(diff.Settings!);
        Assert.Equal((5m, 7m), (change.Before.Value, change.After.Value));
        Assert.Equal(2, diff.CrossVersion!.High);
        Assert.Empty(diff.CrossVersion.Uncertain);
    }

    [Fact]
    public void Matches_menus_repeated_for_each_processor_family_by_their_variable()
    {
        var raphael = Setting("Voltage", 10, 5) with { Variable = "AmdSetupRPL" };
        var phoenix = raphael with { Variable = "AmdSetupPHX", Value = 6 };
        var before = Create([raphael, phoenix]);
        var after = Create([phoenix with { Offset = 11 }, raphael with { Offset = 12, Value = 7 }])
            with
        { Board = Board with { BiosVersion = "1.D0" } };

        var diff = SnapshotDiff.Compare(before, after);

        var change = Assert.Single(diff.Settings!);
        Assert.Equal(("AmdSetupRPL", 5m, 7m), (change.Before.Variable, change.Before.Value, change.After.Value));
        Assert.Equal(2, diff.CrossVersion!.High);
        Assert.Empty(diff.CrossVersion.Uncertain);
    }

    [Fact]
    public void Does_not_match_menus_of_different_processor_families()
    {
        var raphael = Setting("Voltage", 10, 5) with { Variable = "AmdSetupRPL" };
        var phoenix = raphael with { Variable = "AmdSetupPHX", Value = 6 };
        var strix = raphael with { Variable = "AmdSetupSTXKRK", Value = 7 };
        var after = Create([raphael, strix]) with { Board = Board with { BiosVersion = "1.D0" } };

        var diff = SnapshotDiff.Compare(Create([raphael, phoenix]), after);

        Assert.Empty(diff.Settings!);
        Assert.Equal(1, diff.CrossVersion!.High);
        Assert.Equal(["AmdSetupPHX", "AmdSetupSTXKRK"], diff.CrossVersion.Uncertain.Select(s => s.Setting.Variable));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(null, false)]
    public void Diff_warns_about_settings_of_an_unchecked_board(bool? verified, bool expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            (Create(verified is null ? null : [Setting("Voltage", 1, 5)]) with { SettingsVerified = verified ?? false }).Save(path);
            using StringWriter output = new(), errors = new();

            Assert.Equal(ExitCode.Success, SnapshotCommands.Diff(path, path, showAll: false, output, errors, isRedirected: true));

            Assert.Equal(expected, errors.ToString().Contains(ReportContent.UncheckedSettings));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Separates_ambiguous_names_incompatible_types_and_missing_choices_from_changes()
    {
        var before = Create([Setting("Voltage", 1, 5), Setting("Voltage", 2, 6), Setting("XMP", 3, 0),
            Setting("Mode", 4, 1) with { Kind = BiosSettingKind.Choice }, Setting("Old", 5, 1)]);
        var after = Create([Setting("Voltage", 1, 10), Setting("XMP", 3, 1) with { Kind = BiosSettingKind.Toggle },
            Setting("Mode", 4, 2) with { Kind = BiosSettingKind.Choice }, Setting("New", 5, 2)])
            with
        { Board = Board with { BiosVersion = "1.D0" } };

        var diff = SnapshotDiff.Compare(before, after);

        Assert.Empty(diff.Settings!);
        var report = Assert.IsType<VersionComparison>(diff.CrossVersion);
        Assert.Equal(7, report.Uncertain.Count);
        Assert.Equal([("Old", true), ("New", false)], report.Unmatched.Select(s => (s.Setting.Name, s.IsBefore)));
    }

    [Fact]
    public void Compares_choice_labels_not_firmware_codes_and_checks_moved_menus()
    {
        var auto = Setting("Lite Load", 1, 0) with { Kind = BiosSettingKind.Choice, Label = "Auto" };
        var cep = auto with { Name = "CEP", Offset = 2, Label = "Enabled", Help = "Enable CEP" };
        var number = Setting("Voltage", 3, 5);
        var before = Create([auto, cep, number]);
        var after = Create([auto with { Value = 9 }, cep with { Path = ["Advanced"], Label = "Disabled" },
            number with { Path = ["Other"], Value = 10 }]) with
        { Board = Board with { BiosVersion = "1.D0" } };

        var diff = SnapshotDiff.Compare(before, after);

        var change = Assert.Single(diff.Settings!);
        Assert.Equal("CEP", change.After.Name);
        Assert.Equal(MatchConfidence.Medium, change.Confidence);
        Assert.Equal((1, 1, 2), (diff.CrossVersion!.High, diff.CrossVersion.Medium, diff.CrossVersion.Uncertain.Count));
    }

    [Theory]
    [InlineData(null, "Board", "2")]
    [InlineData("MSI", "", "2")]
    [InlineData("MSI", "Board", null)]
    [InlineData("MSI", "Board", "1")]
    public void Rejects_incomplete_identity_or_conflicting_dates(string? vendor, string? model, string? version)
    {
        var board = new BoardInfo(vendor, model, "1", "01/01/2026");
        var before = Create([Setting("XMP", 10, 1)]) with { Board = board };
        var after = before with { Board = board with { BiosVersion = version, BiosDate = "02/01/2026" } };

        Assert.Null(SnapshotDiff.Compare(before, after).Settings);
    }

    [Fact]
    public void Does_not_compare_settings_of_different_boards()
    {
        var before = Create([Setting("XMP", 10, 1)]);
        var after = before with { Board = Board with { Model = "Other", BiosVersion = "1.D0" } };

        Assert.Null(SnapshotDiff.Compare(before, after).Settings);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Does_not_compare_settings_when_either_list_is_empty(bool hasBefore, bool hasAfter)
    {
        var before = Create(hasBefore ? [Setting("XMP", 10, 1)] : []);
        var after = Create(hasAfter ? [Setting("XMP", 10, 1)] : []);

        Assert.Null(SnapshotDiff.Compare(before, after).Settings);
    }

    [Fact]
    public void Finds_changed_sensors_with_equal_names()
    {
        var before = Create(null, [Temperature(40), Temperature(50), Temperature(60)]);
        var after = Create(null, [Temperature(40), Temperature(55), Temperature(60)]);

        var diff = SnapshotDiff.Compare(before, after);

        Assert.Null(diff.Settings);
        var change = Assert.Single(diff.Sensors!);
        Assert.Equal((50, 55), (change.Before.Average, change.After.Average));
    }

    [Fact]
    public void Main_sensors_average_core_clocks_and_leave_out_the_rest()
    {
        var before = Create(null, [Sensor("Clock", "P-Core #1", 5000), Sensor("Clock", "P-Core #2", 5200), Sensor("Clock", "E-Core #1", 4000),
            Sensor("Voltage", "Vcore", 1.25), Sensor("Voltage", "P-Core #1", 1.2)]);
        var after = Create(null, [Sensor("Clock", "P-Core #1", 5100), Sensor("Clock", "P-Core #2", 5300), Sensor("Clock", "E-Core #1", 4000),
            Sensor("Voltage", "Vcore", 1.28), Sensor("Voltage", "P-Core #1", 1.3)]);

        var diff = SnapshotDiff.Compare(before, after);

        Assert.Equal([("Vcore", 1.25, 1.28), ("P-Core, all", 5100, 5200)],
            diff.MainSensors!.Select(c => (c.After.Name, c.Before.Average, c.After.Average)));
        Assert.Equal(4, diff.Sensors!.Count);
    }

    [Theory]
    [InlineData(20, 7.8, true)]
    [InlineData(98, 99.5, false)]
    public void Tells_when_the_load_was_different(double before, double after, bool expected)
    {
        var diff = SnapshotDiff.Compare(
            Create(null, [Sensor("Load", "CPU Total", before)]), Create(null, [Sensor("Load", "CPU Total", after)]));

        Assert.Equal(expected, diff.HasDifferentLoad);
        Assert.Single(diff.Loads!);
    }

    [Fact]
    public void Reports_a_changed_default_even_when_configured_auto_is_unchanged()
    {
        var path = Path.GetTempFileName();
        try
        {
            var before = Load("1.B0", 12);
            var after = Load("1.C0", 16);

            var change = Assert.Single(SnapshotDiff.Compare(before, after).Settings!);

            Assert.Equal(("Auto", "Auto"), (change.Before.Label, change.After.Label));
            Assert.False(change.ConfiguredChanged);
            Assert.Equal(new DefaultChange(new(12, "Mode 12"), new(16, "Mode 16")), change.Default);
            Assert.Null(change.ManufacturingDefault);
        }
        finally
        {
            File.Delete(path);
        }

        Snapshot Load(string version, int mode)
        {
            File.WriteAllText(path, $$$"""
                {"formatVersion":1,"board":{"vendor":"MSI","model":"Board","biosVersion":"{{{version}}}"},
                 "settings":[{"name":"Lite Load","path":["Setup"],"kind":"choice","value":0,"label":"Auto",
                 "variable":"Setup","offset":10,"help":"","default":{"value":{{{mode}}},"label":"Mode {{{mode}}}"}}]}
                """);
            return Snapshot.Load(path);
        }
    }

    [Fact]
    public void Compares_manufacturing_independently_and_never_treats_unknown_as_zero()
    {
        var setting = Setting("AC Loadline", 10, 0);
        var legacy = Create([setting]);
        var old = Create([setting with { Default = new(0, null), ManufacturingDefault = new(10, null) }]);
        var current = Create([setting with { Default = new(0, null), ManufacturingDefault = new(20, null) }]);

        Assert.Empty(SnapshotDiff.Compare(legacy, current).Settings!);
        Assert.Empty(SnapshotDiff.Compare(current, legacy).Settings!);
        var change = Assert.Single(SnapshotDiff.Compare(old, current).Settings!);
        Assert.Null(change.Default);
        Assert.False(change.ConfiguredChanged);
        Assert.Equal(new DefaultChange(new(10, null), new(20, null)), change.ManufacturingDefault);
    }

    [Fact]
    public void Does_not_report_recoded_or_unlabelled_choices_as_default_changes()
    {
        var setting = Setting("Mode", 10, 0) with { Kind = BiosSettingKind.Choice, Label = "Auto" };
        var old = Create([setting with { Default = new(1, "Enabled"), ManufacturingDefault = new(2, null) }]);
        var current = Create([setting with { Default = new(2, "Enabled"), ManufacturingDefault = new(1, null) }])
            with
        { Board = Board with { BiosVersion = "1.D0" } };

        Assert.Empty(SnapshotDiff.Compare(old, current).Settings!);
    }

    [Fact]
    public void Survives_saving_and_loading()
    {
        var path = Path.GetTempFileName();
        try
        {
            var snapshot = Create([Setting("XMP", 10, 1)], [Temperature(40)]);
            snapshot.Save(path);
            var loaded = Snapshot.Load(path);

            Assert.Equal(snapshot.Board, loaded.Board);
            Assert.Equal(snapshot.TakenAt, loaded.TakenAt);
            Assert.Equal(snapshot.Sensors, loaded.Sensors);
            Assert.Empty(SnapshotDiff.Compare(snapshot, loaded).Settings!);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("MAG B760M MORTAR II (MS-7E13)", "true")]
    [InlineData("Unknown board", "false")]
    public void File_says_whether_values_were_verified_on_this_board(string model, string verified)
    {
        SensorSummary[] sensors =
        [
            new("Nuvoton NCT6687D", "Voltage", "CPU VDD2", "V", 1, 1, 1),
            new("Nuvoton NCT6687D", "Voltage", "CPU AUX", "V", 1, 1, 1),
        ];
        var path = Path.GetTempFileName();
        try
        {
            Snapshot.Create(Board with { Model = model }, settings: new([], []), seconds: 3, sensors: new(sensors, [])).Save(path);
            var json = File.ReadAllText(path);

            Assert.Contains($"\"settingsVerified\": {verified}", json);
            Assert.Contains($"\"sensorsVerified\": {verified}", json);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"formatVersion":1,"board":{"model":"X"},"intelRapl":{"pl1Watts":253}}""")]
    [InlineData("""{"formatVersion":2,"board":{"model":"X"}}""")]
    public void Rejects_other_files(string content)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, content);
            Assert.Throws<InvalidDataException>(() => Snapshot.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Comparison_states_what_limits_it()
    {
        var first = Create([Setting("Voltage", 1, 5)], [new("CPU", "Load", "CPU Total", "%", 5, 5, 5)]);
        var busy = first with { Seconds = 9, Sensors = [new("CPU", "Load", "CPU Total", "%", 90, 90, 90)] };

        Assert.Empty(Notes(first with { SettingsVerified = true }, first with { SettingsVerified = true }));
        Assert.Equal([DiffNote.UncheckedSettings], Notes(first with { SettingsVerified = false }, first with { SettingsVerified = true }));
        Assert.Equal([DiffNote.DifferentLoad, DiffNote.DifferentDuration],
            Notes(first with { SettingsVerified = true }, busy with { SettingsVerified = true }));
        Assert.Equal([DiffNote.NoSettings, DiffNote.NoSensors], Notes(first, Create(null)));
        Assert.Equal([DiffNote.DifferentFirmware], Notes(first, first with { Board = Board with { Model = "Other" } }));
        Assert.Contains(DiffNote.CrossVersion, Notes(first, first with { Board = Board with { BiosVersion = "1.D0" } }));

        static IReadOnlyList<DiffNote> Notes(Snapshot before, Snapshot after) => SnapshotDiff.Compare(before, after).Notes;
    }

    [Fact]
    public void Every_limit_of_a_comparison_has_a_text_in_each_interface()
    {
        var snapshot = Create(null);

        Assert.All(Enum.GetValues<DiffNote>(), note =>
        {
            Assert.NotEmpty(SnapshotDiffPrinter.Describe(note, snapshot, snapshot));
            Assert.NotEmpty(ProbeTools.Describe(note, snapshot, snapshot));
        });
    }

    [Fact]
    public void Command_line_prints_every_limit_of_a_comparison()
    {
        var first = Create([Setting("Voltage", 1, 5)], [new("CPU", "Load", "CPU Total", "%", 5, 5, 5)]) with { SettingsVerified = false };
        Snapshot[] others =
        [
            Create(null),
            first with { Board = Board with { Model = "Other" } },
            first with { Board = Board with { BiosVersion = "1.D0" } },
            first with { Seconds = 9, Sensors = [new("CPU", "Load", "CPU Total", "%", 90, 90, 90)] },
        ];

        Assert.All(others, other => Assert.Equal(SnapshotDiff.Compare(first, other).Notes.Order(), FindPrinted(first, other)));
        Assert.Equal(Enum.GetValues<DiffNote>(), others.SelectMany(other => SnapshotDiff.Compare(first, other).Notes).Distinct().Order());

        static IEnumerable<DiffNote> FindPrinted(Snapshot before, Snapshot after)
        {
            var (old, current) = (Path.GetTempFileName(), Path.GetTempFileName());
            try
            {
                before.Save(old);
                after.Save(current);
                using var output = new StringWriter();
                SnapshotCommands.Diff(old, current, showAll: false, output, output, isRedirected: true);
                var text = output.ToString();
                return [.. Enum.GetValues<DiffNote>().Where(note => text.Contains(SnapshotDiffPrinter.Describe(note, before, after)))];
            }
            finally
            {
                File.Delete(old);
                File.Delete(current);
            }
        }
    }

    [Theory]
    [InlineData(false, "\nUseful? A star on GitHub helps others find it: https://github.com/vadyaravadim/rigpolice-probe\n")]
    [InlineData(true, "")]
    public void Asks_for_a_star_only_in_a_terminal(bool redirected, string expected)
    {
        using var output = new StringWriter();

        SnapshotCommands.PrintStarRequest(output, redirected);

        Assert.Equal(expected, output.ToString().ReplaceLineEndings("\n"));
    }

    private static Snapshot Create(IReadOnlyList<SnapshotSetting>? settings, IReadOnlyList<SensorSummary>? sensors = null) =>
        Snapshot.Create(Board, seconds: 3, sensors: sensors is null ? null : new(sensors, [])) with { Settings = settings };

    private static SnapshotSetting Setting(string name, int offset, decimal value) =>
        new(name, ["Setup"], BiosSettingKind.Number, value, null, "", "CpuSetup", offset);

    private static SensorSummary Sensor(string type, string name, double value) =>
        new("CPU", type, name, "", value, value, value);

    private static SensorSummary Temperature(double value) =>
        new("SSD", "Temperature", "Temperature", "°C", value, value, value);
}
