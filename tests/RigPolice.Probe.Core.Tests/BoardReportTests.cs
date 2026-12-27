using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Tests;

public class BoardReportTests
{
    private static readonly BoardInfo Board = new("ASUS", "ROG & Co", "3202", "05/08/2026");

    [Fact]
    public void Suggests_one_familiar_setting_of_each_kind_and_puts_changed_ones_first()
    {
        var report = Create(
        [
            Value("Load XMP Setting", 1, 1),
            Value("DMI Gen4 Preset", 5, 7),
            Value("CPU Fan1 level 1 Temperature", 40, 40),
            Value("CPU Fan1 level 2 Temperature", 65, 45),
            Value("Package Power Limit MSR Lock", 1, 0),
        ]);

        Assert.Equal(
            ["CPU Fan1 level 2 Temperature", "Load XMP Setting"], report.Suggested.Select(value => value.Setting.Name));
    }

    [Fact]
    public void Prefers_the_shortest_menu_path()
    {
        var report = Create(
        [
            Value("SVM Mode", 1, 1, "Setup", "My Favorite"),
            Value("SVM Mode", 1, 1, "Setup", "Advanced", "Power", "CPU"),
            Value("SVM Mode", 1, 1, "Setup", "Advanced", "CPU"),
        ]);

        Assert.Equal(["Setup", "Advanced", "CPU"], Assert.Single(report.Suggested).Setting.Path);
    }

    [Fact]
    public void Link_fills_the_fields_of_the_issue_form()
    {
        var report = Create([Value("A|B XMP", 1, 0)], "Variables:  12\nResult: ok");
        var fields = Fields(report.Link);

        Assert.True(report.LinkHasCheck);
        Assert.Equal("Board report: ASUS ROG & Co", fields["title"]);
        Assert.Equal("ASUS ROG & Co, BIOS 3202 (05/08/2026)", fields["board"]);
        Assert.Equal("0.2.0+1", fields["version"]);
        Assert.Equal("Variables: 12\nResult: ok", fields["check"]);
        Assert.EndsWith("| Setup > A\\|B XMP | Enabled |  | Yes |", fields["settings"]);

        var form = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "board-report.yml"));
        Assert.All(fields.Keys.Except(["template", "title"]), field => Assert.Contains($"    id: {field}", form));
    }

    [Fact]
    public void Long_check_output_is_printed_for_pasting_instead_of_breaking_the_link()
    {
        var check = new string('x', BoardReport.MaxEscapedLinkLength);
        var report = Create([Value("SVM Mode", 1, 1)], check);
        using var output = new StringWriter();
        report.Write(output, check);

        Assert.False(report.LinkHasCheck);
        Assert.DoesNotContain("check", Fields(report.Link).Keys);
        Assert.Contains(check, output.ToString());
    }

    [Theory]
    [InlineData("Long Duration Package Power Limit", "Power Limit 1 Override")]
    [InlineData("\e{a1#\e{f3#Long Duration Power Limit %4d.%03d", "Power Limit 1 Time Window")]
    [InlineData("C-States Control", "C-State Un-demotion")]
    [InlineData("CPU Load-line Calibration", "CPU Input Voltage Load-line Calibration")]
    [InlineData("CPU Q-Fan Control", "CPU Fan Speed")]
    [InlineData("Restore on AC/Power Loss", "Power Loss Notification")]
    public void Skips_lookalikes_of_a_familiar_setting(string familiar, string lookalike)
    {
        var report = Create([Value(lookalike, 1, 0), Value(familiar, 1, 1, "Setup", "Deeper", "Menu")]);

        Assert.Equal(familiar, Assert.Single(report.Suggested).Setting.Name);
    }

    [Fact]
    public void Says_when_the_default_is_unknown() =>
        Assert.EndsWith("| Unknown |", Fields(Create([Value("SVM Mode", 1, null)]).Link)["settings"]);

    [Fact]
    public void Removes_terminal_codes_from_names()
    {
        var report = Create([Value("CPU Load-Line Calibration\e{p200#\e[1;37;mLevel %d\e[;;m", 1, 1)]);
        using var output = new StringWriter();
        report.Write(output, "");

        Assert.Contains("Setup > CPU Load-Line Calibration = Enabled", output.ToString());
        Assert.DoesNotContain("%1B", report.Link);
    }

    [Fact]
    public void Removes_placeholders_from_option_labels()
    {
        var report = Create([Value("Load XMP Setting", 1, 0) with { Label = "XMP %d.%d Profile 1" }]);
        using var output = new StringWriter();
        report.Write(output, "");

        Assert.Contains("Setup > Load XMP Setting = XMP Profile 1 (not the default)", output.ToString());
        Assert.EndsWith("| XMP Profile 1 |  | Yes |", Fields(report.Link)["settings"]);
    }

    private static BoardReport Create(IReadOnlyList<BiosSettingValue> values, string check = "ok") =>
        BoardReport.Create(Board, "0.2.0+1", check, values);

    private static Dictionary<string, string> Fields(string link) => new Uri(link).Query[1..].Split('&')
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));

    private static BiosSettingValue Value(string name, decimal value, decimal? defaultValue, params string[] path)
    {
        var setting = new BiosSetting(
            name, "", path.Length == 0 ? ["Setup"] : path, BiosSettingKind.Choice,
            new BiosSettingLocation("Setup", Guid.Empty, 1, 0, 1, false), [new BiosOption("Enabled", 1)])
        {
            DefaultValue = defaultValue,
        };
        return new BiosSettingValue(setting, value, value == 1 ? "Enabled" : null);
    }
}
