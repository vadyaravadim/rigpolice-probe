using System.Text.RegularExpressions;
using System.Xml;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal sealed record ReportFacts(
    IReadOnlyList<string> Cpu, IReadOnlyList<string> Graphics, IReadOnlyList<string> Memory, IReadOnlyList<string> PowerLimits)
{
    public static ReportFacts Select(Snapshot snapshot)
    {
        var processors = MainSensors.SelectLoads(snapshot.Sensors ?? [])
            .Where(sensor => sensor.Name == "CPU Total").Select(sensor => sensor.Device);
        var graphics = (snapshot.Pc?.Pcie ?? []).Where(device => device.Kind == "Graphics").Select(device => device.Name);
        var memory = (snapshot.Pc?.Memory ?? [])
            .GroupBy(module => (module.SizeGb, module.Type, module.Speed))
            .Select(kit => $"{kit.Count()} x {kit.Key.SizeGb:0.#} GB {kit.Key.Type}{(kit.Key.Speed is { } speed ? $", {speed} MT/s" : "")}");

        return new ReportFacts(
            [.. processors.Select(ReportContent.Clean)], [.. graphics.Select(ReportContent.Clean)], [.. memory.Select(ReportContent.Clean)],
            snapshot.IntelRapl is { } rapl
                ? [$"PL1 {Limit(rapl.Pl1Watts, rapl.Pl1Enabled)}, PL2 {Limit(rapl.Pl2Watts, rapl.Pl2Enabled)}, Tau {rapl.TauSeconds:0.##} s"]
                : []);

        static string Limit(double watts, bool enabled) => $"{watts:0.#} W{(enabled ? "" : " (disabled)")}";
    }
}

/// <summary>What a shared report shows and how values read, the same for the web page and the link.</summary>
internal static partial class ReportContent
{
    public const string UncheckedSettings =
        "BIOS settings were not checked against the BIOS menu on this board model, so values may be wrong.";

    public static IReadOnlyList<SensorSummary> SelectReadings(IReadOnlyList<SensorSummary> sensors) =>
        [.. MainSensors.SelectLoads(sensors), .. MainSensors.Select(sensors)];

    public static IReadOnlyList<SnapshotSetting> SelectChanged(IReadOnlyList<SnapshotSetting> settings) =>
    [
        .. settings
            .Where(IsChanged)
            .GroupBy(setting => (setting.Variable, setting.Offset, setting.Value))
            .Select(entries => entries.OrderByDescending(IsTuning)
                .ThenBy(setting => setting.Path.Contains("My Favorite")).ThenBy(setting => setting.Path.Count).First()),
    ];

    public static bool IsChanged(SnapshotSetting setting) => setting.Default is { } value && value.Value != setting.Value;

    public static bool IsTuning(SnapshotSetting setting) => setting.Path.Any(menu => TuningMenu().IsMatch(menu));

    public static string Configured(SnapshotSetting setting, decimal value, string? label) =>
        label ?? ConfiguredValue.From(setting.Name, setting.Help, setting.Kind, value, label)?.Display ?? $"{value}";

    public static string Title(SensorSummary sensor) => Clean($"{sensor.Name}, {sensor.Type.ToLowerInvariant()}");

    public static string Measured(double value, string unit) => unit switch
    {
        "V" => $"{value:0.000} V",
        "MHz" => $"{value:0} MHz",
        _ => $"{value:0.#} {unit}",
    };

    /// <summary>Also drops the characters that XML does not allow.</summary>
    public static string Clean(string text) =>
        RemovePlaceholders(string.Concat(text.EnumerateRunes().Where(rune => rune.Value > char.MaxValue || XmlConvert.IsXmlChar((char)rune.Value))));

    public static string RemovePlaceholders(string text) => JoinSpaces(Placeholders().Replace(text, "")).Trim();

    public static string JoinSpaces(string text) => Spaces().Replace(text, " ");

    [GeneratedRegex(@"^(?:Overclocking|OC|(?:Ai |OC |Extreme )?Tweaker)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TuningMenu();

    [GeneratedRegex(@"%\d*d(?:\.%\d*d)?")]
    private static partial Regex Placeholders();

    [GeneratedRegex(" {2,}")]
    private static partial Regex Spaces();
}
