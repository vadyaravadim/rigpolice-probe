using System.Buffers.Text;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal sealed record ReportLink(
    string? Vendor, string Board, string? Bios, string? Date,
    IReadOnlyList<string> Cpu, IReadOnlyList<string> Graphics, IReadOnlyList<string> Memory, IReadOnlyList<string> Limits,
    int? Seconds, IReadOnlyList<string[]> Readings, IReadOnlyList<string[]> Settings, int? Changed,
    bool? SettingsVerified, bool? SensorsVerified, bool Incomplete)
{
    public const int MaxLength = 1800;
    public const int MaxDataLength = 65_536;
    public const int MaxText = 120;
    public const int MaxFacts = 8;
    public const int MaxReadings = 40;
    public const int MaxSettings = 100;
    public const string Prefix = "https://rigpolice.com/system/bios-report/#1.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static int Print(string snapshotPath)
    {
        var report = Create(Snapshot.Load(snapshotPath)).Shorten();
        var url = report.GetUrl();
        var title = $"BIOS report: {report.Board}, BIOS {report.Bios ?? "unknown"}"
            .Replace('[', '(').Replace(']', ')').Replace("\\", "", StringComparison.Ordinal);

        Console.WriteLine($"Snapshot: {snapshotPath}");
        Console.WriteLine();
        Console.WriteLine(url);
        Console.WriteLine();
        Console.WriteLine("Markdown:");
        Console.WriteLine($"[{title}]({url})");
        Console.WriteLine();
        Console.WriteLine("BBCode:");
        Console.WriteLine($"[url={url}]{title}[/url]");
        Console.WriteLine();
        if (report.Changed is { } changed)
            Console.WriteLine($"It shows {report.Settings.Count} of {changed} changed BIOS settings. For all settings, use rigprobe report --html.");
        Console.WriteLine("The report is inside the link: Probe sent nothing. Open it before you share it, because a posted link cannot be taken back.");
        return ExitCode.Success;
    }

    public static ReportLink Create(Snapshot snapshot)
    {
        var facts = ReportFacts.Select(snapshot);
        var hasDefaults = snapshot.Settings?.Any(setting => setting.Default is not null) ?? false;
        var changed = ReportContent.SelectChanged(snapshot.Settings ?? []);
        var tuning = changed.Where(ReportContent.IsTuning).ToList();
        var readings = ReportContent.SelectReadings(snapshot.Sensors ?? []);
        var hasSeveralGpus = readings.Where(IsGpu).DistinctBy(sensor => sensor.Device).Count() > 1;

        return new ReportLink(
            Cut(snapshot.Board.Vendor), Cut(snapshot.Board.Model) ?? "Unknown board",
            snapshot.Board.BiosVersion is null ? null : Cut(snapshot.Board.BiosDate is { } date
                ? $"{snapshot.Board.BiosVersion} ({date})" : snapshot.Board.BiosVersion),
            snapshot.TakenAt is { } taken ? $"{taken:yyyy-MM-dd}" : null,
            CutFacts(facts.Cpu), CutFacts(facts.Graphics), CutFacts(facts.Memory), CutFacts(facts.PowerLimits),
            snapshot.Seconds is >= 0 ? snapshot.Seconds : null,
            [
                .. readings.Take(MaxReadings).Select(sensor => (string[])
                [
                    Cut(ReportContent.Title(hasSeveralGpus && IsGpu(sensor) ? sensor with { Name = $"{sensor.Name} ({sensor.Device})" } : sensor)), Cut(ReportContent.Measured(sensor.Average, sensor.Unit)),
                    Cut(ReportContent.Measured(sensor.Max, sensor.Unit)),
                ]),
            ],
            [
                .. (tuning.Count > 0 ? tuning : changed).Take(MaxSettings).Select(setting => (string[])
                [
                    Cut(string.Join(" > ", setting.Path.Skip(1))), Cut(setting.Name),
                    Cut(ReportContent.Configured(setting, setting.Value, setting.Label)),
                    Cut(ReportContent.Configured(setting, setting.Default!.Value, setting.Default.Label)),
                ]),
            ],
            hasDefaults ? changed.Count : null,
            snapshot.SettingsVerified, snapshot.SensorsVerified, snapshot.Warnings is { Count: > 0 });

        static IReadOnlyList<string> CutFacts(IReadOnlyList<string> values) => [.. values.Take(MaxFacts).Select(value => Cut(value))];
        static bool IsGpu(SensorSummary sensor) => sensor.Name.StartsWith("GPU ", StringComparison.Ordinal);
    }

    public ReportLink Shorten()
    {
        for (var count = Settings.Count; count >= 0; count--)
        {
            var report = this with { Settings = [.. Settings.Take(count)] };
            if (JsonSerializer.SerializeToUtf8Bytes(report, JsonOptions).Length <= MaxDataLength && report.GetUrl().Length <= MaxLength)
                return report;
        }

        throw new InvalidDataException("The report does not fit into a link. Use rigprobe report --html.");
    }

    public string GetUrl()
    {
        using var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.SmallestSize))
            JsonSerializer.Serialize(zlib, this, JsonOptions);
        return Prefix + Base64Url.EncodeToString(data.ToArray());
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    private static string? Cut(string? text)
    {
        if (text is null)
            return null;

        var clean = ReportContent.Clean(text);
        if (clean.Length <= MaxText)
            return clean;

        var length = MaxText - 3;
        return clean[..(char.IsHighSurrogate(clean[length - 1]) ? length - 1 : length)] + "...";
    }
}
