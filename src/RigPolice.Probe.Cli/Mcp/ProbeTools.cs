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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null);

internal sealed record FoundSnapshots(int Total, IReadOnlyList<SnapshotOverview> Snapshots);

internal sealed record FoundSetting(
    string Name, IReadOnlyList<string> Menu, decimal Value, string? Label,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Help = null);

internal sealed record FoundSettings(int Total, IReadOnlyList<FoundSetting> Settings, bool? Verified);

internal sealed record FoundSensors(int Total, int? Seconds, IReadOnlyList<SensorSummary> Sensors, bool? Verified);

internal sealed record ChangedSetting(string Name, IReadOnlyList<string> Menu, string Before, string After);

internal sealed record ChangedSensor(string Device, string Type, string Name, string Unit, double Before, double After);

internal sealed record Comparison(
    IReadOnlyList<string> Warnings, int? TotalSettings, IReadOnlyList<ChangedSetting>? Settings,
    IReadOnlyList<PcChange>? Hardware, IReadOnlyList<ChangedSensor>? Load, int? TotalSensors,
    IReadOnlyList<ChangedSensor>? Sensors);

internal delegate Task<Snapshot> TakeSnapshot(
    string? image, int seconds, Action<int> onSecond, CancellationToken cancellationToken);

/// <summary>
/// Tools for AI clients. They return facts and never advice, and they cannot change the BIOS or Windows.
/// Answers are kept short, because a whole snapshot is too large for a model.
/// </summary>
internal sealed class ProbeTools(
    SnapshotFolder folder, TakeSnapshot take, Func<PcInfo> readPc, Func<FoundImage> findImage,
    Func<string?, string> getSnapshotCommand)
{
    private const int MaxResults = 50, MaxSeconds = 120;
    private readonly SemaphoreSlim _measuring = new(1, 1);

    [McpServerTool(Name = "list_snapshots", Title = "List snapshots", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists saved snapshots of this PC, newest first, up to 50.")]
    public FoundSnapshots ListSnapshots()
    {
        var found = folder.ReadAll().Select(s => Describe(s.Name, s.Snapshot)).ToList();
        return new FoundSnapshots(found.Count, [.. found.Take(MaxResults)]);
    }

    [McpServerTool(Name = "take_snapshot", Title = "Take a snapshot", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the sensors, hardware and, if there is a BIOS image of the installed version, the BIOS settings right "
        + "now, and saves them as a new snapshot. If settings are missing, the note says how to add them. Windows asks the user "
        + "for administrator rights each time, so tell the user first: the request may only blink on the taskbar. To measure "
        + "under load, ask the user to start the load first.")]
    public async Task<SnapshotOverview> TakeSnapshot(
        [Description("Name of the new snapshot, for example ac-loadline-50. Letters, digits, hyphens and underscores.")] string name,
        [Description("How long to measure, from 1 to 120 seconds. Use 60 to compare readings under load."), Range(1, MaxSeconds)] int seconds = 10,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (seconds is < 1 or > MaxSeconds)
            throw new McpException($"seconds must be from 1 to {MaxSeconds}.");

        // Two measurements at once would disturb each other.
        if (!await _measuring.WaitAsync(0))
            throw new McpException("Another snapshot is being taken. Wait until it is finished.");

        try
        {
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
        }
        finally
        {
            _measuring.Release();
        }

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

    [McpServerTool(Name = "find_settings", Title = "Find BIOS settings", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Finds BIOS settings in a snapshot by a part of their name or menu, for example loadline, XMP or power limit. "
        + "Settings that the BIOS menu hides are included, so a value may have no effect.")]
    public FoundSettings FindSettings(
        [Description("Snapshot name from list_snapshots.")] string snapshot,
        [Description("Part of the setting or menu name, in English.")] string text,
        [Description("Add the help text of each setting.")] bool includeHelp = false)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new McpException("Give a part of the setting name. A snapshot has thousands of settings.");

        var source = folder.Load(snapshot);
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
            [.. found.Take(MaxResults).Select(s => new FoundSetting(s.Name, s.Path, s.Value, s.Label, includeHelp ? s.Help : null))],
            source.SettingsVerified);
    }

    [McpServerTool(Name = "read_sensors", Title = "Read sensors from a snapshot", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns sensor readings from a snapshot: minimum, average and maximum. Without text it returns CPU and GPU load "
        + "and the main voltages, power, temperatures and clocks. Returns up to 50; if total is higher, use a narrower text.")]
    public FoundSensors ReadSensors(
        [Description("Snapshot name from list_snapshots.")] string snapshot,
        [Description("Part of a device, type or sensor name, for example Voltage, P-Core or 990 PRO.")] string? text = null)
    {
        var source = folder.Load(snapshot);
        if (source.Sensors is not { } sensors)
            throw new McpException($"Snapshot \"{snapshot}\" has no sensors.");

        var found = string.IsNullOrWhiteSpace(text)
            ? MainSensors.SelectLoads(sensors).Concat(MainSensors.Select(sensors))
            : sensors.Where(s => Matches(s, text));
        var all = found.ToList();

        return new FoundSensors(all.Count, source.Seconds, [.. all.Take(MaxResults)], source.SensorsVerified);
    }

    [McpServerTool(Name = "compare_snapshots", Title = "Compare two snapshots", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Shows what changed between two snapshots: BIOS settings, hardware, load and average readings. "
        + "It does not prove that a setting caused a change. Read the warnings first. Without text it returns the main sensors. "
        + "Returns up to 50 settings and 50 sensors; if a total is higher, use a narrower text.")]
    public Comparison CompareSnapshots(
        [Description("Name of the earlier snapshot.")] string before,
        [Description("Name of the later snapshot.")] string after,
        [Description("Part of a setting, menu, device, type or sensor name. Searches every changed sensor, not only the main ones.")]
        string? text = null)
    {
        var old = folder.Load(before);
        var current = folder.Load(after);
        var diff = SnapshotDiff.Compare(old, current);

        var warnings = new List<string>();
        if (diff.Settings is null)
            warnings.Add(SnapshotDiff.HaveSameBios(old, current)
                ? "BIOS settings were not compared: a snapshot has none."
                : "BIOS settings were not compared: the snapshots are from different boards or BIOS versions.");
        if (diff.Sensors is null)
            warnings.Add("Sensors were not compared: a snapshot has none.");
        if (diff.HasDifferentLoad)
            warnings.Add("The load was different, and that alone changes the readings.");
        if (diff.Sensors is not null && old.Seconds != current.Seconds)
            warnings.Add($"The sensors were measured for different times: {old.Seconds} s and {current.Seconds} s.");

        var all = string.IsNullOrWhiteSpace(text);
        var settings = diff.Settings?.Where(c => all || Matches(c.After, text!)).ToList();
        var sensors = (all ? diff.MainSensors : diff.Sensors?.Where(c => Matches(c.After, text!)))?.ToList();

        return new Comparison(
            warnings,
            settings?.Count,
            settings?.Take(MaxResults)
                .Select(c => new ChangedSetting(c.After.Name, c.After.Path, Describe(c.Before), Describe(c.After))).ToList(),
            diff.Pc,
            ToChanges(diff.Loads),
            sensors?.Count,
            ToChanges(sensors?.Take(MaxResults)));
    }

    [McpServerTool(Name = "read_hardware", Title = "Read memory, PCI Express and displays", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads memory modules and their speed, PCI Express links, and displays right now. Needs no administrator rights. "
        + "Graphics cards lower the PCI Express generation at idle.")]
    public PcInfo ReadHardware() => readPc();

    private static bool Matches(SnapshotSetting setting, string text) =>
        setting.Path.Append(setting.Name).Any(part => part.Contains(text, StringComparison.OrdinalIgnoreCase));

    private static bool Matches(SensorSummary sensor, string text) =>
        $"{sensor.Device}\n{sensor.Type}\n{sensor.Name}".Contains(text, StringComparison.OrdinalIgnoreCase);

    private static SnapshotOverview Describe(string name, Snapshot snapshot) => new(
        name, snapshot.TakenAt, snapshot.Board, snapshot.Settings?.Count ?? 0, snapshot.Sensors?.Count ?? 0,
        snapshot.Seconds, snapshot.SettingsVerified, snapshot.SensorsVerified);

    private static List<ChangedSensor>? ToChanges(IEnumerable<SensorChange>? changes) =>
        changes?.Select(c => new ChangedSensor(
            c.After.Device, c.After.Type, c.After.Name, c.After.Unit, c.Before.Average, c.After.Average)).ToList();

    private static string Describe(SnapshotSetting setting) =>
        setting.Label is null ? $"{setting.Value}" : $"{setting.Label} ({setting.Value})";
}
