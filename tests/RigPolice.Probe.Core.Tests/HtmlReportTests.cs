using System.Globalization;
using System.Text.RegularExpressions;
using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public class HtmlReportTests
{
    private static readonly BoardInfo Board = new("ASUS", "ROG <b>&\u001b Co", "3202", "05/08/2026");

    [Fact]
    public void Shows_hardware_readings_and_settings_of_the_snapshot()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var html = HtmlReport.Create(Snapshot.Create(
            Board,
            new([Value("Load XMP Setting", 1, 0, "Setup", "Tweaker")], []),
            10,
            new([new("Test CPU", "Load", "CPU Total", "%", 5, 7.84, 9), new("Test CPU", "Power", "CPU Package", "W", 50, 56.17, 64.39)], []),
            new PcInfo(
                [new("DIMMA2", 32, "DDR5", "Maker", "Part", 6400, 6400, 1.4), new("DIMMB2", 32, "DDR5", "Maker", "Part", 6400, 6400, 1.4)],
                [new("Graphics", "Test GPU", 4, 16, 5, 16, "32.0.32031.5009", new DateOnly(2026, 12, 13))],
                [new("Test display", 2560, 1440, 180, 240)])) with
        {
            IntelRapl = new IntelRapl(125, 253, 56, true, false),
            Timing = new SensorTiming(12.34, 10),
        }, "1.2.3");

        Assert.Contains("Average over 12.3 s,", html);

        Assert.Contains("<dt>CPU</dt><dd>Test CPU</dd>", html);
        Assert.Contains("<dd>Test GPU</dd>", html);
        Assert.Contains("<dd>2 x 32 GB DDR5, 6400 MT/s</dd>", html);
        Assert.Contains("<dd>PL1 125 W, PL2 253 W (disabled), Tau 56 s</dd>", html);
        Assert.Contains("<span>CPU Package, power</span><strong>56.2 W</strong><small>max 64.4 W</small>", html);
        Assert.Contains("<td>Gen4 x16</td><td>Gen5 x16</td><td>32.0.32031.5009 (2026-12-13)</td>", html);
        Assert.Contains("<td>2560x1440, 180 Hz</td><td>240 Hz</td>", html);
        Assert.Contains("<td>Load XMP Setting</td><td>Enabled</td><td>0</td>", html);
        Assert.Contains("RigPolice Probe 1.2.3", html);
    }

    [Fact]
    public void Shows_the_driver_date_in_the_gregorian_calendar_in_every_locale()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var html = HtmlReport.Create(Snapshot.Create(Board, pc: new PcInfo([], [new("Graphics", "Test GPU", 4, 16, 5, 16, "1.0", new DateOnly(2026, 12, 13))], [])), "1");

            Assert.Contains("<td>1.0 (2026-12-13)</td>", html);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Shows_an_unknown_driver_and_escapes_a_driver_version()
    {
        var html = HtmlReport.Create(Snapshot.Create(Board, pc: new PcInfo([],
            [new("Graphics", "A", 4, 16, 4, 16), new("Graphics", "B", 4, 16, 4, 16, "<1.0 & co>")], [])), "1");

        Assert.Contains("<td>Graphics: A</td><td>Gen4 x16</td><td>Gen4 x16</td><td>unknown</td>", html);
        Assert.Contains("<td>&lt;1.0 &amp; co&gt;</td>", html);
    }

    [Fact]
    public void Escapes_text_from_the_snapshot_and_drops_control_characters()
    {
        var html = HtmlReport.Create(Snapshot.Create(Board, new([Value("<script>alert(1)</script>", 1, 0)], [])), "1");

        Assert.Contains("<h1>ROG &lt;b&gt;&amp; Co</h1>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Single(Regex.Matches(html, "<script"));
    }

    [Fact]
    public void Loads_nothing_from_outside_the_file_and_keeps_its_style_and_script_intact()
    {
        var html = HtmlReport.Create(Snapshot.Create(Board, new([Value("SVM Mode", 1, 0)], [])), "1");

        Assert.Contains("default-src 'none'", html);
        Assert.DoesNotContain(" src=", html);
        Assert.DoesNotContain("@import", html);
        Assert.All(Regex.Matches(html, "url\\(\"?(.{5})"), match => Assert.Equal("data:", match.Groups[1].Value));
        Assert.All(Regex.Matches(html, "<link [^>]*href=\"(.{5})"), match => Assert.Equal("data:", match.Groups[1].Value));
        var inline = Regex.Matches(html, "<(style|script)>(.*?)</\\1>", RegexOptions.Singleline);
        Assert.Equal(2, inline.Count);
        Assert.All(inline, match => Assert.DoesNotMatch("&(amp|lt|gt);", match.Groups[2].Value));
    }

    [Fact]
    public void Lists_each_changed_setting_once_and_puts_the_tuning_menu_first()
    {
        var html = HtmlReport.Create(Snapshot.Create(Board, new(
        [
            Value("Fan Mode", 1, 0, "Setup", "Monitor"),
            At(1, Value("AC Loadline", 50, 0, "Setup", "Advanced", "CPU")),
            At(1, Value("AC Loadline", 50, 0, "Setup", "Ai Tweaker", "Power")),
            At(2, Value("Same", 1, 1, "Setup", "Ai Tweaker")),
            At(3, Value("No default", 1, null, "Setup", "Ai Tweaker")),
        ], [])), "1");
        var changed = html[html.IndexOf("Changed BIOS settings: 2", StringComparison.Ordinal)..html.IndexOf("All BIOS settings: 5", StringComparison.Ordinal)];

        Assert.Equal(
            ["Setup &gt; Ai Tweaker ", "Setup &gt; Monitor "],
            Regex.Matches(changed, "<summary>(.*?)<small>").Select(match => match.Groups[1].Value));
        Assert.Single(Regex.Matches(changed, "AC Loadline<small>Power</small>"));
        Assert.Single(Regex.Matches(changed, "<details open"));
        Assert.DoesNotContain("No default", changed);
    }

    [Fact]
    public void Does_not_report_zero_changes_when_defaults_or_settings_are_missing()
    {
        var withoutDefaults = HtmlReport.Create(Snapshot.Create(Board, new([Value("SVM Mode", 1, null)], [])), "1");
        var empty = HtmlReport.Create(Snapshot.Create(Board, new([], [])), "1");

        Assert.Contains("Changed BIOS settings: unknown", withoutDefaults);
        Assert.Contains("This snapshot has no BIOS settings.", empty);
        Assert.DoesNotContain("Changed BIOS settings: 0", withoutDefaults + empty);
    }

    [Fact]
    public void Prefers_a_real_menu_over_favorites_and_recognizes_the_ROG_tuning_menu()
    {
        var html = HtmlReport.Create(Snapshot.Create(Board, new(
        [
            Value("SVM Mode", 1, 0, "Setup", "My Favorite"),
            Value("SVM Mode", 1, 0, "Setup", "Advanced", "CPU"),
            At(1, Value("AC Loadline", 50, 0, "Setup", "Extreme Tweaker")),
        ], [])), "1");
        var changed = html[..html.IndexOf("All BIOS settings: 3", StringComparison.Ordinal)];

        Assert.Equal(
            ["Setup &gt; Extreme Tweaker ", "Setup &gt; Advanced "],
            Regex.Matches(changed, "<summary>(.*?)<small>").Select(match => match.Groups[1].Value));
    }

    [Fact]
    public void Accepts_a_snapshot_with_hardware_lists_removed_by_hand()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"formatVersion":1,"board":{"model":"X"},"pc":{}}""");
            Assert.Contains("<h1>X</h1>", HtmlReport.Create(Snapshot.Load(path), "1"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Says_what_is_missing_or_not_verified()
    {
        var html = HtmlReport.Create(Snapshot.Create(Board, sensors: new([], ["No driver."])), "1");
        var unverified = HtmlReport.Create(Snapshot.Create(Board, new([], [])), "1");

        Assert.Contains("<p class=\"warning\">No driver.</p>", html);
        Assert.Contains("This snapshot has no BIOS settings.", html);
        Assert.Contains("BIOS settings were not checked against the BIOS menu", unverified);
    }

    [Fact]
    public void Saves_the_page_and_never_replaces_the_snapshot()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var snapshot = Path.Combine(folder.FullName, "one.json");
            var output = Path.Combine(folder.FullName, "report.html");
            Snapshot.Create(Board).Save(snapshot);
            var before = File.ReadAllText(snapshot);

            Assert.Equal(ExitCode.Success, HtmlReport.Save(snapshot, output));
            Assert.StartsWith("<!DOCTYPE html>", File.ReadAllText(output));
            Assert.Throws<ArgumentException>(() => HtmlReport.Save(snapshot, snapshot));
            Assert.Throws<IOException>(() => HtmlReport.Save(snapshot, @"\\?\" + snapshot));
            Assert.Throws<IOException>(() => HtmlReport.Save(snapshot, snapshot + "::$DATA"));
            Assert.Equal(before, File.ReadAllText(snapshot));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static BiosSettingValue At(int offset, BiosSettingValue value) =>
        value with { Setting = value.Setting with { Location = value.Setting.Location with { Offset = offset } } };

    private static BiosSettingValue Value(string name, decimal value, decimal? defaultValue, params string[] path) => new(
        new BiosSetting(
            name, "", path.Length == 0 ? ["Setup"] : path, BiosSettingKind.Choice,
            new BiosSettingLocation("Setup", Guid.Empty, 4, 0, 1, false), [])
        {
            DefaultValue = defaultValue,
        },
        value, value == 1 ? "Enabled" : null);
}
