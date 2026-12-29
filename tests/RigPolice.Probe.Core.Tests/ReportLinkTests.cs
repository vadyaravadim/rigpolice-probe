using System.Buffers.Text;
using System.Globalization;
using System.IO.Compression;
using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public class ReportLinkTests
{
    private const string Example = """{"vendor":"Test Vendor","board":"TEST BOARD (MS-0000)","bios":"1.23 (01/02/2026)","date":"2026-03-04","cpu":["Test CPU"],"graphics":["Test GPU"],"memory":["2 x 16 GB DDR5, 6000 MT/s"],"limits":["PL1 125 W, PL2 253 W, Tau 56 s"],"seconds":10,"readings":[["CPU Total, load","7.8 %","9 %"],["CPU Package, power","56.2 W","64.4 W"]],"settings":[["Overclocking > CPU Features","CPU Mode","Enabled","0"]],"changed":2,"settingsVerified":false,"sensorsVerified":false,"incomplete":true}""";

    [Fact]
    public void Holds_the_format_that_the_site_reads()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var snapshot = Snapshot.Create(
            new BoardInfo("Test Vendor", "TEST BOARD (MS-0000)", "1.23", "01/02/2026"),
            new([Value("CPU Mode", 1, "Setup", "Overclocking", "CPU Features"), Value("Fan Mode", 2, "Setup", "Monitor")], []),
            10,
            new([new("Test CPU", "Load", "CPU Total", "%", 5, 7.84, 9), new("Test CPU", "Power", "CPU Package", "W", 50, 56.17, 64.39)], ["No driver."]),
            new PcInfo(
                [new("A2", 16, "DDR5", "Maker", "Part", 6000, 6000, 1.4), new("B2", 16, "DDR5", "Maker", "Part", 6000, 6000, 1.4)],
                [new("Graphics", "Test GPU", 4, 16, 4, 16)], [])) with
        {
            TakenAt = new DateTimeOffset(2026, 3, 4, 23, 0, 0, TimeSpan.FromHours(3)),
            IntelRapl = new IntelRapl(125, 253, 56, true, true),
        };

        Assert.Equal(Example, Read(ReportLink.Create(snapshot).GetUrl()));
    }

    [Fact]
    public void Drops_settings_from_the_end_until_the_link_fits_and_keeps_the_total()
    {
        var random = new Random(1);
        var values = Enumerable.Range(0, 90).Select(index => Value(
            string.Concat(Enumerable.Range(0, 40).Select(_ => (char)random.Next('A', 'Z'))), index + 1, "Setup", "Overclocking"));
        var full = ReportLink.Create(Snapshot.Create(new BoardInfo("V", "M", "1", null), new([.. values], [])));

        var link = full.Shorten();

        Assert.InRange(link.GetUrl().Length, ReportLink.MaxLength - 100, ReportLink.MaxLength);
        Assert.InRange(link.Settings.Count, 1, 89);
        Assert.Equal(full.Settings.Take(link.Settings.Count), link.Settings);
        Assert.Equal(90, link.Changed);
    }

    [Fact]
    public void Cuts_long_text_to_the_limit_that_the_site_accepts()
    {
        var report = ReportLink.Create(Snapshot.Create(new BoardInfo(null, new string('x', 500), null, null)));

        Assert.Equal(new string('x', ReportLink.MaxText - 3) + "...", report.Board);
    }

    [Fact]
    public void Cuts_before_a_character_that_would_be_split()
    {
        var emoji = char.ConvertFromUtf32(0x1F600);
        var report = ReportLink.Create(Snapshot.Create(new BoardInfo(null, new string('x', 116) + emoji + emoji + emoji, null, null)));

        Assert.Equal(new string('x', 116) + "...", report.Board);
    }

    [Fact]
    public void Stays_under_the_size_that_the_site_unpacks_even_when_it_compresses_well()
    {
        var text = new string((char)0x4E00, ReportLink.MaxText);
        var values = Enumerable.Range(1, 100).Select(offset =>
        {
            var value = Value(text, offset, text, "Overclocking", text);
            return value with { Label = text };
        });

        var link = ReportLink.Create(Snapshot.Create(new BoardInfo("V", "M", "1", null), new([.. values], []))).Shorten();

        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(Read(link.GetUrl())), 1, ReportLink.MaxDataLength);
        Assert.InRange(link.Settings.Count, 1, 99);
    }

    [Fact]
    public void Names_the_graphics_card_when_there_are_several()
    {
        static SensorSummary Load(string device) => new(device, "Load", "GPU Core", "%", 1, 2, 3);
        static IEnumerable<string> Names(params SensorSummary[] sensors) =>
            ReportLink.Create(Snapshot.Create(new BoardInfo("V", "M", "1", null), sensors: new([.. sensors], []))).Readings.Select(r => r[0]);

        Assert.Equal(["GPU Core (RTX 4080), load", "GPU Core (UHD 770), load"], Names(Load("RTX 4080"), Load("UHD 770")));
        Assert.Equal(["GPU Core, load"], Names(Load("RTX 4080")));
    }

    [Fact]
    public void Does_not_report_zero_changes_when_settings_were_not_read() =>
        Assert.Null(ReportLink.Create(Snapshot.Create(new BoardInfo("V", "M", "1", null))).Changed);

    private static string Read(string url)
    {
        Assert.StartsWith(ReportLink.Prefix, url);
        using var data = new MemoryStream(Base64Url.DecodeFromChars(url.AsSpan(ReportLink.Prefix.Length)));
        using var zlib = new ZLibStream(data, CompressionMode.Decompress);
        using var reader = new StreamReader(zlib);
        return reader.ReadToEnd();
    }

    private static BiosSettingValue Value(string name, decimal value, params string[] path) => new(
        new BiosSetting(
            name, "", path, BiosSettingKind.Choice,
            new BiosSettingLocation("Setup", Guid.Empty, 1000, (int)value, 1, false), [])
        {
            DefaultValue = 0,
        },
        value, value == 1 ? "Enabled" : null);
}
