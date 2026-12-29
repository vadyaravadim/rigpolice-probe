using System.Reflection;
using System.Xml;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static partial class HtmlReport
{
    internal const string UncheckedSettings =
        "BIOS settings were not checked against the BIOS menu on this board model, so values may be wrong.";

    private const string SiteUrl = "https://rigpolice.com/system/bios-settings-reader/?utm_source=probe&utm_medium=report&utm_campaign=rigpolice-probe";
    private const string RepositoryUrl = "https://github.com/vadyaravadim/rigpolice-probe";
    private const string ContentPolicy = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:";

    public static int Save(string snapshotPath, string output)
    {
        if (Path.GetFullPath(snapshotPath).Equals(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--output must not be the snapshot itself.");

        using (File.OpenRead(snapshotPath))
            File.WriteAllText(output, Create(Snapshot.Load(snapshotPath), ProbeVersion.WithoutCommit));
        Console.WriteLine($"Snapshot: {snapshotPath}");
        Console.WriteLine($"Saved to {output}");
        Console.WriteLine("It shows your hardware, BIOS settings and sensor readings, so look through it before you share it.");
        return ExitCode.Success;
    }

    public static string Create(Snapshot snapshot, string probeVersion)
    {
        var board = snapshot.Board;
        var title = Clean($"{board.Model ?? "Unknown board"}, BIOS {board.BiosVersion ?? "unknown"}");
        var page = new XElement("html", new XAttribute("lang", "en"),
            new XElement("head",
                new XElement("meta", new XAttribute("charset", "utf-8")),
                new XElement("meta", new XAttribute("http-equiv", "Content-Security-Policy"), new XAttribute("content", ContentPolicy)),
                new XElement("meta", new XAttribute("name", "viewport"), new XAttribute("content", "width=device-width, initial-scale=1")),
                new XElement("title", $"{title} | RigPolice Probe"),
                new XElement("link", new XAttribute("rel", "icon"),
                    new XAttribute("href", "data:image/svg+xml," + Uri.EscapeDataString(ReadResource("beacon.svg")))),
                new XElement("style", ReadResource("report.css"))),
            new XElement("body",
                Header(snapshot),
                new XElement("main",
                    Warnings(snapshot),
                    Overview(snapshot),
                    Readings(snapshot),
                    ChangedSettings(snapshot.Settings),
                    Hardware(snapshot.Pc),
                    AllSettings(snapshot.Settings)),
                Footer(probeVersion),
                new XElement("script", ReadResource("report.js"))));

        return "<!DOCTYPE html>\n" + page.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement Header(Snapshot snapshot) => new("header",
        new XElement("a", Class("brand"), new XAttribute("href", SiteUrl),
            XElement.Parse(ReadResource("beacon.svg")),
            new XElement("span", "RigPolice Probe")),
        new XElement("h1", Clean(snapshot.Board.Model ?? "Unknown board")),
        new XElement("p", Clean(string.Join(" / ", new[]
        {
            snapshot.Board.Vendor,
            $"BIOS {snapshot.Board.BiosVersion ?? "unknown"}{(snapshot.Board.BiosDate is { } date ? $" ({date})" : "")}",
            snapshot.TakenAt is { } taken ? $"snapshot of {taken:yyyy-MM-dd}" : null,
        }.OfType<string>()))));

    private static IEnumerable<XElement> Warnings(Snapshot snapshot)
    {
        List<string> warnings = [.. snapshot.Warnings ?? []];
        if (snapshot.SettingsVerified is false)
            warnings.Add(UncheckedSettings);
        if (snapshot.SensorsVerified is false)
            warnings.Add("Motherboard sensors were not checked on this board model, so their names and values may be wrong.");
        return warnings.Select(warning => new XElement("p", Class("warning"), Clean(warning)));
    }

    internal static IReadOnlyList<(string Name, IReadOnlyList<string> Values)> SelectFacts(Snapshot snapshot)
    {
        var processors = MainSensors.SelectLoads(snapshot.Sensors ?? [])
            .Where(sensor => sensor.Name == "CPU Total").Select(sensor => sensor.Device);
        var graphics = (snapshot.Pc?.Pcie ?? []).Where(device => device.Kind == "Graphics").Select(device => device.Name);
        var memory = (snapshot.Pc?.Memory ?? [])
            .GroupBy(module => (module.SizeGb, module.Type, module.Speed))
            .Select(kit => $"{kit.Count()} x {kit.Key.SizeGb:0.#} GB {kit.Key.Type}{(kit.Key.Speed is { } speed ? $", {speed} MT/s" : "")}");
        var limits = snapshot.IntelRapl is { } rapl
            ? [$"PL1 {Limit(rapl.Pl1Watts, rapl.Pl1Enabled)}, PL2 {Limit(rapl.Pl2Watts, rapl.Pl2Enabled)}, Tau {rapl.TauSeconds:0.##} s"]
            : Array.Empty<string>();

        return
        [
            ("CPU", [.. processors.Select(Clean)]), ("Graphics", [.. graphics.Select(Clean)]),
            ("Memory", [.. memory.Select(Clean)]), ("Programmed power limits", limits),
        ];

        static string Limit(double watts, bool enabled) => $"{watts:0.#} W{(enabled ? "" : " (disabled)")}";
    }

    internal static IReadOnlyList<SensorSummary> SelectReadings(IReadOnlyList<SensorSummary> sensors) =>
        [.. MainSensors.SelectLoads(sensors), .. MainSensors.Select(sensors)];

    internal static IReadOnlyList<SnapshotSetting> SelectChanged(IReadOnlyList<SnapshotSetting> settings) =>
    [
        .. settings
            .Where(IsChanged)
            .GroupBy(setting => (setting.Variable, setting.Offset, setting.Value))
            .Select(entries => entries.OrderByDescending(IsTuning)
                .ThenBy(setting => setting.Path.Contains("My Favorite")).ThenBy(setting => setting.Path.Count).First()),
    ];

    private static XElement? Overview(Snapshot snapshot)
    {
        var known = SelectFacts(snapshot).Where(fact => fact.Values.Count > 0).ToList();
        return known.Count == 0 ? null : new XElement("dl", known.Select(fact => new XElement("div",
            new XElement("dt", fact.Name),
            fact.Values.Select(value => new XElement("dd", value)))));
    }

    private static XElement? Readings(Snapshot snapshot)
    {
        if (snapshot.Sensors is not { } sensors)
            return null;

        var main = SelectReadings(sensors);
        return main.Count == 0 ? null : Section("Main readings",
            $"Average{((snapshot.Timing?.ElapsedSeconds ?? snapshot.Seconds) is { } seconds ? $" over {seconds:0.#} s" : "")}, with the highest value below. They depend on the load at that moment.",
            main.GroupBy(sensor => sensor.Device).Select(device => new XElement("div", Class("device"),
                new XElement("h3", Clean(device.Key)),
                new XElement("div", Class("tiles"), device.Select(sensor => new XElement("div", Class("tile"),
                    new XElement("span", Title(sensor)),
                    new XElement("strong", Clean(Measured(sensor.Average, sensor.Unit))),
                    new XElement("small", Clean($"max {Measured(sensor.Max, sensor.Unit)}"))))))));
    }

    private static XElement ChangedSettings(IReadOnlyList<SnapshotSetting>? settings)
    {
        if (settings is not { Count: > 0 })
            return Section("BIOS settings", "This snapshot has no BIOS settings.");
        if (settings.All(setting => setting.Default is null))
            return Section("Changed BIOS settings: unknown", "This snapshot has no default values to compare with.");

        var changed = SelectChanged(settings)
            .GroupBy(setting => string.Join(" > ", setting.Path.Take(2)))
            .OrderByDescending(menu => menu.Any(IsTuning))
            .ToList();
        return Section($"Changed BIOS settings: {changed.Sum(menu => menu.Count())}",
            "Saved values that differ from the default in the BIOS image. The BIOS can change some of them itself, and "
            + "settings without a known default are not counted here.",
            changed.Select((menu, index) => Menu(menu.Key, menu, index == 0, setting =>
                string.Join(" > ", setting.Path.Skip(2)))));
    }

    private static XElement? AllSettings(IReadOnlyList<SnapshotSetting>? settings) =>
        settings is not { Count: > 0 } ? null : Section($"All BIOS settings: {settings.Count}",
            "Includes settings that the BIOS menu hides. The same setting can appear in several menus.",
            new XElement("input", new XAttribute("id", "find"), new XAttribute("type", "search"),
                new XAttribute("placeholder", "Find a setting, for example loadline"), new XAttribute("aria-label", "Find a setting")),
            new XElement("p", new XAttribute("id", "found"), new XAttribute("role", "status"), ""),
            new XElement("div", new XAttribute("id", "all"), settings
                .GroupBy(setting => string.Join(" > ", setting.Path))
                .Select(menu => Menu(menu.Key, menu, false, _ => ""))));

    private static XElement Menu(
        string name, IEnumerable<SnapshotSetting> settings, bool isOpen, Func<SnapshotSetting, string> getSubmenu)
    {
        var rows = settings.ToList();
        return new XElement("details", isOpen ? new XAttribute("open", "") : null,
            new XElement("summary", Clean(name), " ", new XElement("small", rows.Count)),
            Table(["Setting", "Value", "Default"], rows.Select(setting => new XElement("tr",
                IsChanged(setting) ? Class("changed") : null,
                new XElement("td", Clean(setting.Name),
                    getSubmenu(setting) is { Length: > 0 } submenu ? new XElement("small", Clean(submenu)) : null),
                new XElement("td", Clean(Configured(setting, setting.Value, setting.Label))),
                new XElement("td", setting.Default is { } value ? Clean(Configured(setting, value.Value, value.Label)) : "unknown")))));
    }

    private static XElement? Hardware(PcInfo? pc) => pc is null ? null : Section("Hardware",
        "PCI Express links show the current state. Graphics cards lower the generation at idle.",
        Table(["Memory", "Size", "Runs at"], (pc.Memory ?? []).Select(module => Row(
            $"{module.Slot}: {module.Manufacturer} {module.PartNumber}", $"{module.SizeGb:0.#} GB {module.Type}",
            $"{(module.Speed is { } speed ? $"{speed} MT/s" : "unknown")}{(module.Voltage is { } voltage ? $", {voltage:0.###} V" : "")}"))),
        Table(["PCI Express", "Link", "Supports", "Driver"], (pc.Pcie ?? []).Select(device => Row(
            $"{device.Kind}: {device.Name}", $"Gen{device.Generation} x{device.Lanes}", $"Gen{device.MaxGeneration} x{device.MaxLanes}",
            device.DriverVersion is { } version ? $"{version}{(device.DriverDate is { } date ? FormattableString.Invariant($" ({date:yyyy-MM-dd})") : "")}" : "unknown"))),
        Table(["Display", "Mode", "Up to"], (pc.Displays ?? []).Select(display => Row(
            display.Name, $"{display.Width}x{display.Height}, {display.RefreshRate:0.##} Hz", $"{display.MaxRefreshRate} Hz"))));

    private static XElement Footer(string probeVersion) => new("footer",
        new XElement("p", $"Made with RigPolice Probe {probeVersion}, a free read-only tool that shows BIOS settings and sensors from Windows."),
        new XElement("p",
            new XElement("a", new XAttribute("href", SiteUrl), "Make your own report"), " / ",
            new XElement("a", new XAttribute("href", RepositoryUrl), "Source code on GitHub")));

    private static XElement Section(string title, string note, params object?[] content) =>
        new("section", new XElement("h2", title), new XElement("p", Class("note"), note), content);

    private static XElement? Table(string[] columns, IEnumerable<XElement> rows) =>
        rows.ToList() is not { Count: > 0 } known ? null : new XElement("table",
            new XElement("thead", new XElement("tr", columns.Select(column => new XElement("th", column)))),
            new XElement("tbody", known));

    private static XElement Row(params string[] cells) => new("tr", cells.Select(cell => new XElement("td", Clean(cell))));

    private static XAttribute Class(string name) => new("class", name);

    private static bool IsChanged(SnapshotSetting setting) => setting.Default is { } value && value.Value != setting.Value;

    internal static bool IsTuning(SnapshotSetting setting) => setting.Path.Any(menu => TuningMenu().IsMatch(menu));

    internal static string Configured(SnapshotSetting setting, decimal value, string? label) =>
        label ?? ConfiguredValue.From(setting.Name, setting.Help, setting.Kind, value, label)?.Display ?? $"{value}";

    internal static string Title(SensorSummary sensor) => Clean($"{sensor.Name}, {sensor.Type.ToLowerInvariant()}");

    internal static string Measured(double value, string unit) => unit switch
    {
        "V" => $"{value:0.000} V",
        "MHz" => $"{value:0} MHz",
        _ => $"{value:0.#} {unit}",
    };

    internal static string Clean(string text) =>
        BoardReport.Clean(string.Concat(text.EnumerateRunes().Where(rune => rune.Value > char.MaxValue || XmlConvert.IsXmlChar((char)rune.Value))));

    private static string ReadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"report/{name}")
            ?? throw new InvalidOperationException($"{name} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"^(?:Overclocking|OC|(?:Ai |OC |Extreme )?Tweaker)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TuningMenu();
}
