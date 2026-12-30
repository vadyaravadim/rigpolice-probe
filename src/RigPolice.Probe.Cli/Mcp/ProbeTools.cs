using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli.Mcp;

internal sealed record SnapshotOverview(
    string Name, DateTimeOffset? TakenAt, BoardInfo Board, int Settings, int Sensors, int? Seconds,
    bool? SettingsVerified, bool? SensorsVerified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Warnings = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SensorTiming? Timing = null);

internal sealed record FoundSnapshots(int Total, IReadOnlyList<SnapshotOverview> Snapshots);

internal sealed record FoundSetting(
    string Name, IReadOnlyList<string> Menu, decimal Value, string? Label,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Help = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FirmwareDefault? Default = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FirmwareDefault? ManufacturingDefault = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConfiguredValue? Configured = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SensorSummary? RelatedMeasurement = null);

internal sealed record FoundSettings(int Total, IReadOnlyList<FoundSetting> Settings, bool? Verified);

internal sealed record FoundSensors(int Total, int? Seconds, IReadOnlyList<SensorSummary> Sensors, bool? Verified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SensorTiming? Timing = null);

internal sealed record ChangedSetting(string Name, IReadOnlyList<string> Menu, string Before, string After,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Confidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DefaultChange? Default = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DefaultChange? ManufacturingDefault = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChangedSensor? RelatedMeasurement = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConfiguredValue? ConfiguredBefore = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConfiguredValue? ConfiguredAfter = null);

internal sealed record PendingSetting(string Side, string Name, IReadOnlyList<string> Menu, string Configured);

internal sealed record VersionReport(
    string? BeforeBios, string? AfterBios, int HighMatches, int MediumMatches,
    int TotalUncertain, IReadOnlyList<PendingSetting> Uncertain,
    int TotalUnmatched, IReadOnlyList<PendingSetting> Unmatched);

internal sealed record ChangedSensor(string Device, string Type, string Name, string Unit, double Before, double After);

internal sealed record MenuChange(string Kind, string Setting, IReadOnlyList<string> Before, IReadOnlyList<string> After);

internal sealed record ImageComparison(
    BoardInfo Before, BoardInfo After, int StandardCompared, int ManufacturingCompared, int Uncertain, int Unmatched,
    int TotalChanges, IReadOnlyList<FirmwareSettingChange> Changes, int TotalMenuChanges, IReadOnlyList<MenuChange> Menu,
    IReadOnlyList<string> Warnings);

internal sealed record Comparison(
    IReadOnlyList<string> Warnings, int? TotalSettings, IReadOnlyList<ChangedSetting>? Settings,
    IReadOnlyList<PcChange>? Hardware, IReadOnlyList<ChangedSensor>? Load, int? TotalSensors,
    IReadOnlyList<ChangedSensor>? Sensors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VersionReport? CrossVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IntelRaplComparison? IntelRapl = null);

internal delegate Task<Snapshot> TakeSnapshot(
    string? image, int seconds, Action<int> onSecond, CancellationToken cancellationToken);

/// <summary>
/// Tools for AI clients. They return facts and never advice, and they cannot change the BIOS or Windows.
/// Answers are kept short, because a whole snapshot is too large for a model.
/// </summary>
internal sealed class ProbeTools(
    SnapshotFolder folder, BiosFolder bios, TakeSnapshot take, Func<PcInfo> readPc, Func<FoundImage> findImage,
    Func<string?, string> getSnapshotCommand, Func<IDisposable> startMeasurement)
{
    private const int MaxResults = 50, MaxSeconds = 120;

    [McpServerTool(Name = "list_snapshots", Title = "List snapshots", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Up to 50 saved snapshots, newest first.")]
    public FoundSnapshots ListSnapshots()
    {
        var found = folder.ReadAll().Select(s => Describe(s.Name, s.Snapshot)).ToList();
        return new FoundSnapshots(found.Count, [.. found.Take(MaxResults)]);
    }

    [McpServerTool(Name = "take_snapshot", Title = "Take a snapshot", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Save live sensors and hardware, plus BIOS settings with a matching image. See note and warnings for missing data. "
        + "Warn first: the Windows admin prompt may only flash on the taskbar. For load tests ask the user to start the load first.")]
    public async Task<SnapshotOverview> TakeSnapshot(
        [Description("New name: letters, digits, hyphens, underscores.")] string name,
        [Description("1–120 seconds; use 60 under load."), Range(1, MaxSeconds)] int seconds = 10,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (seconds is < 1 or > MaxSeconds)
            throw new McpException($"seconds must be from 1 to {MaxSeconds}.");

        // Two measurements at once would disturb each other.
        using var measurement = startMeasurement();

        var file = folder.GetNewFile(name);
        var image = await Task.Run(findImage, cancellationToken);
        Snapshot snapshot;
        try
        {
            snapshot = await take(image.Path, seconds, Report, cancellationToken);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new McpException(
                $"{exception.Message} The user can allow the request on the next try, or run this command in PowerShell opened as administrator, then "
                + $"continue with snapshot \"{name}\": {getSnapshotCommand(image.Path)} --output {McpCommand.QuoteForPowerShell(file)} --seconds {seconds}\n{image.Note}");
        }

        cancellationToken.ThrowIfCancellationRequested();
        snapshot.Save(file, FileMode.CreateNew);
        return Describe(name, snapshot) with { Note = image.Note };

        void Report(int measured)
        {
            if (!cancellationToken.IsCancellationRequested)
                progress?.Report(new ProgressNotificationValue
                {
                    Progress = measured,
                    Total = seconds,
                    Message = $"Measured {measured} of {seconds} s",
                });
        }
    }

    [McpServerTool(Name = "find_settings", Title = "Find BIOS settings", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Find up to 50 saved BIOS settings, including hidden ones that may have no effect. Related readings are not applied settings.")]
    public FoundSettings FindSettings(
        [Description("Name from list_snapshots.")] string snapshot,
        [Description("English setting or menu substring.")] string text,
        [Description("Include BIOS help.")] bool includeHelp = false)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new McpException("Give a part of the setting name. A snapshot has thousands of settings.");

        var source = Load(snapshot);
        if (source.Settings is null)
            throw new McpException($"Snapshot \"{snapshot}\" has no BIOS settings.");

        // Matching names come first. Several menus can show the same stored value, so each one is listed once.
        var found = source.Settings
            .Where(s => Matches(s, text))
            .OrderByDescending(s => s.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(s => (s.Variable, s.Offset))
            .ToList();

        return new FoundSettings(
            found.Count,
            [.. found.Take(MaxResults).Select(s => new FoundSetting(s.Name, s.Path, s.Value, s.Label,
                includeHelp ? s.Help : null, s.Default, s.ManufacturingDefault,
                ConfiguredValue.From(s), MainSensors.RelatedMeasurement(s, source)))],
            source.SettingsVerified);
    }

    [McpServerTool(Name = "read_sensors", Title = "Read sensors from a snapshot", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Saved min, average and max. Default: CPU/GPU load and main voltages, power, temperatures and clocks. "
        + "Narrow text if total exceeds 50. With timing present, drives have no peaks: temperatures are from the end, rates and activity are averages.")]
    public FoundSensors ReadSensors(
        [Description("Name from list_snapshots.")] string snapshot,
        [Description("Device, type or sensor substring.")] string text = "")
    {
        var source = Load(snapshot);
        if (source.Sensors is not { } sensors)
            throw new McpException($"Snapshot \"{snapshot}\" has no sensors.");

        var found = string.IsNullOrWhiteSpace(text)
            ? MainSensors.SelectLoads(sensors).Concat(MainSensors.Select(sensors))
            : sensors.Where(s => Matches(s, text));
        var all = found.ToList();

        return new FoundSensors(all.Count, source.Seconds, [.. all.Take(MaxResults)], source.SensorsVerified, source.Timing);
    }

    [McpServerTool(Name = "compare_bios_images", Title = "Compare BIOS files", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Compare two unpacked BIOS files for one board offline. Static defaults and menus only; matches and renames "
        + "are heuristic. biosVersion comes from SMBIOS in the file. On ASRock it is not the release number, so name the files. "
        + "Paths are relative to rigprobe/bios. Up to 50 per list.")]
    public ImageComparison CompareBiosImages(
        [Description("First BIOS file path.")] string before,
        [Description("Second BIOS file path.")] string after,
        [Description("Skip this many in each list."), Range(0, int.MaxValue)] int skip = 0)
    {
        if (skip < 0)
            throw new McpException("Skip must be non-negative.");
        var first = bios.Load(before);
        var second = bios.Load(after);
        var diff = FirmwareImageDiff.Compare(first, second);
        diff.RequireComparableDefaults();
        var menu = diff.Menu;
        var total = menu.Added.Count + menu.Removed.Count + menu.Renamed.Count +
            menu.ChangedOptions.Count + menu.ChangedHelp.Count + menu.Aliases.Count;

        return new ImageComparison(diff.Before, diff.After, diff.StandardCompared, diff.ManufacturingCompared,
            diff.Uncertain, diff.Unmatched, diff.Changes.Count, [.. diff.Changes.Skip(skip).Take(MaxResults)],
            total, [.. DescribeMenu(menu).Skip(skip).Take(MaxResults)],
            [.. first.Warnings.Select(w => $"Before: {w}"), .. second.Warnings.Select(w => $"After: {w}")]);
    }

    private static IEnumerable<MenuChange> DescribeMenu(FirmwareMenuDiff menu)
    {
        foreach (var setting in menu.Added)
            yield return new("added", Name(setting), [], []);
        foreach (var setting in menu.Removed)
            yield return new("removed", Name(setting), [], []);
        foreach (var pair in menu.Renamed)
            yield return new("probableRename", Name(pair.After), [pair.Before.Name], [pair.After.Name]);
        foreach (var pair in menu.ChangedOptions)
            yield return new("options", Name(pair.After),
                Options(pair.Before, pair.After), Options(pair.After, pair.Before));
        foreach (var pair in menu.ChangedHelp)
            yield return new("help", Name(pair.After), [pair.Before.Help], [pair.After.Help]);
        foreach (var group in menu.Aliases)
        {
            var location = group.Entries[0].Location;
            var names = group.Entries.Select(Name).ToList();
            yield return new("aliases", $"{location.Variable}+{location.Offset}",
                group.IsBefore ? names : [], group.IsBefore ? [] : names);
        }

        static string Name(BiosSetting setting) => string.Join(" > ", setting.Path.Append(setting.Name));
        static List<string> Options(BiosSetting source, BiosSetting other) =>
            [.. source.Options.Except(other.Options).Select(o => $"{o.Label} ({o.Value})")];
    }

    [McpServerTool(Name = "compare_snapshots", Title = "Compare two snapshots", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Compare snapshots: configured values, changed defaults, hardware, load and measured averages. "
        + "RAPL is programmed, not necessarily enforced. Read warnings; no causality implied. "
        + "Main sensors by default. Narrow text above 50 settings or 50 sensors.")]
    public Comparison CompareSnapshots(
        [Description("Earlier snapshot name.")] string before,
        [Description("Later snapshot name.")] string after,
        [Description("Setting, menu, device, type or sensor substring. Searches all changed sensors.")]
        string text = "")
    {
        var old = Load(before);
        var current = Load(after);
        var diff = SnapshotDiff.Compare(old, current);

        List<string> warnings =
        [
            .. old.Warnings?.Select(w => $"Before: {w}") ?? [],
            .. current.Warnings?.Select(w => $"After: {w}") ?? [],
            .. diff.Notes.Select(note => Describe(note, old, current)),
        ];

        var all = string.IsNullOrWhiteSpace(text);
        var settings = diff.Settings?.Where(c => all || Matches(c.After, text) || Matches(c.Before, text)).ToList();
        var sensors = (all ? diff.MainSensors : diff.Sensors?.Where(c => Matches(c.After, text)))?.ToList();

        VersionReport? report = null;
        if (diff.CrossVersion is { } versions && settings is not null)
        {
            var uncertain = versions.Uncertain.Where(s => all || Matches(s.Setting, text)).ToList();
            var unmatched = versions.Unmatched.Where(s => all || Matches(s.Setting, text)).ToList();
            var remaining = MaxResults - settings.Count;
            if (uncertain.Count + unmatched.Count > remaining)
                warnings.Add($"Changed, uncertain and unmatched entries share a limit of {MaxResults}. Narrow the text filter to see omitted entries.");
            report = new VersionReport(old.Board.BiosVersion, current.Board.BiosVersion, versions.High, versions.Medium,
                uncertain.Count, DescribePending(uncertain.Take(remaining)),
                unmatched.Count, DescribePending(unmatched.Take(remaining - uncertain.Count)));
        }

        return new Comparison(
            warnings,
            settings?.Count,
            settings?.Take(MaxResults)
                .Select(c => new ChangedSetting(c.After.Name, c.After.Path, Describe(c.Before), Describe(c.After),
                    c.Confidence?.ToString(), c.Default, c.ManufacturingDefault,
                    MainSensors.RelatedMeasurement(c, old, current) is { } pair ? ToChange(pair) : null,
                    ConfiguredValue.From(c.Before), ConfiguredValue.From(c.After))).ToList(),
            diff.Pc,
            ToChanges(diff.Loads),
            sensors?.Count,
            ToChanges(sensors?.Take(MaxResults)),
            report, diff.IntelRapl);
    }

    [McpServerTool(Name = "read_hardware", Title = "Read memory, PCI Express and displays", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Live RAM modules and speed, PCIe links with the driver version and date of each device, and displays. No admin required. GPU PCIe generation may drop at idle.")]
    public PcInfo ReadHardware() => readPc();

    private Snapshot Load(string name)
    {
        try
        {
            return folder.Load(name);
        }
        catch (FileNotFoundException exception)
        {
            throw new McpException($"{exception.Message} Call list_snapshots to see the names.");
        }
    }

    internal static string Describe(DiffNote note, Snapshot before, Snapshot after) => note switch
    {
        DiffNote.NoSettings => "BIOS settings were not compared: a snapshot has none.",
        DiffNote.DifferentFirmware => "BIOS settings were not compared: board or firmware identity differs or is incomplete.",
        DiffNote.UncheckedSettings => ReportContent.UncheckedSettings,
        DiffNote.NoSensors => "Sensors were not compared: a snapshot has none.",
        DiffNote.DifferentLoad => "The load was different, and that alone changes the readings.",
        DiffNote.DifferentDuration => $"The sensors were measured for different times: {before.Seconds} s and {after.Seconds} s.",
        DiffNote.CrossVersion => "Cross-version matches are heuristic. Defaults are compared only when known on both sides. "
            + "Auto may behave differently. Match counts cover both full snapshots.",
        _ => throw new ArgumentOutOfRangeException(nameof(note)),
    };

    private static bool Matches(SnapshotSetting setting, string text) =>
        setting.Path.Append(setting.Name).Any(part => part.Contains(text, StringComparison.OrdinalIgnoreCase));

    private static bool Matches(SensorSummary sensor, string text) =>
        $"{sensor.Device}\n{sensor.Type}\n{sensor.Name}".Contains(text, StringComparison.OrdinalIgnoreCase);

    private static SnapshotOverview Describe(string name, Snapshot snapshot) => new(
        name, snapshot.TakenAt, snapshot.Board, snapshot.Settings?.Count ?? 0, snapshot.Sensors?.Count ?? 0,
        snapshot.Seconds, snapshot.SettingsVerified, snapshot.SensorsVerified, Warnings: snapshot.Warnings, Timing: snapshot.Timing);

    private static List<ChangedSensor>? ToChanges(IEnumerable<SensorChange>? changes) =>
        changes?.Select(ToChange).ToList();

    private static ChangedSensor ToChange(SensorChange c) =>
        new(c.After.Device, c.After.Type, c.After.Name, c.After.Unit, c.Before.Average, c.After.Average);

    private static List<PendingSetting> DescribePending(IEnumerable<UnresolvedSetting> entries) =>
        [.. entries.Select(s => new PendingSetting(s.IsBefore ? "before" : "after",
            s.Setting.Name, s.Setting.Path, Describe(s.Setting)))];

    private static string Describe(SnapshotSetting setting) =>
        setting.Label is null ? $"{setting.Value}" : $"{setting.Label} ({setting.Value})";
}
