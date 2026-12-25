using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli.Mcp;

internal sealed record SnapshotOverview(
    string Name, DateTimeOffset? TakenAt, BoardInfo Board, int Settings, int Sensors, int? Seconds,
    bool? SettingsVerified, bool? SensorsVerified);

internal sealed record FoundSetting(
    string Name, IReadOnlyList<string> Menu, decimal Value, string? Label, string? Help);

internal sealed record FoundSettings(int Total, IReadOnlyList<FoundSetting> Settings, bool? Verified);

internal sealed record FoundSensors(int? Seconds, IReadOnlyList<SensorSummary> Sensors, bool? Verified);

internal sealed record ChangedSetting(string Name, IReadOnlyList<string> Menu, string Before, string After);

internal sealed record ChangedSensor(string Device, string Type, string Name, string Unit, double Before, double After);

internal sealed record Comparison(
    IReadOnlyList<string> Warnings, IReadOnlyList<ChangedSetting>? Settings, IReadOnlyList<PcChange>? Hardware,
    IReadOnlyList<ChangedSensor>? Load, IReadOnlyList<ChangedSensor>? Sensors);

/// <summary>
/// Tools for AI clients. They return facts and never advice, and they cannot change the BIOS or Windows.
/// Answers are kept short, because a whole snapshot is too large for a model.
/// </summary>
/// <param name="take">Takes a snapshot for the given number of seconds.</param>
internal sealed class ProbeTools(SnapshotFolder folder, Func<int, Snapshot> take, Func<PcInfo> readPc)
{
    private const int MaxResults = 50, MaxSeconds = 120;
    private readonly SemaphoreSlim _measuring = new(1, 1);

    [McpServerTool(Name = "list_snapshots", Title = "List snapshots", ReadOnly = true, OpenWorld = false)]
    [Description("Lists saved snapshots of this PC, newest first.")]
    public IReadOnlyList<SnapshotOverview> ListSnapshots() =>
    [
        .. folder.ReadAll().Select(s => new SnapshotOverview(
            s.Name, s.Snapshot.TakenAt, s.Snapshot.Board, s.Snapshot.Settings?.Count ?? 0, s.Snapshot.Sensors?.Count ?? 0,
            s.Snapshot.Seconds, s.Snapshot.SettingsVerified, s.Snapshot.SensorsVerified))
    ];

    [McpServerTool(Name = "take_snapshot", Title = "Take a snapshot", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Reads the sensors, hardware and, if the server was started with a BIOS image, the BIOS settings right now, "
        + "and saves them as a new snapshot. Needs administrator rights. To measure under load, ask the user to start "
        + "the load first.")]
    public async Task<SnapshotOverview> TakeSnapshot(
        [Description("Name of the new snapshot, for example ac-loadline-50. Letters, digits, hyphens and underscores.")] string name,
        [Description("How long to measure, from 1 to 120 seconds. Use 60 to compare readings under load.")] int seconds = 10)
    {
        if (seconds is < 1 or > MaxSeconds)
            throw new McpException($"seconds must be from 1 to {MaxSeconds}.");

        // Two measurements at once would disturb each other.
        if (!await _measuring.WaitAsync(0))
            throw new McpException("Another snapshot is being taken. Wait until it is finished.");

        try
        {
            var file = folder.GetNewFile(name);
            var snapshot = await Task.Run(() => take(seconds));
            snapshot.Save(file);

            return new SnapshotOverview(
                name, snapshot.TakenAt, snapshot.Board, snapshot.Settings?.Count ?? 0, snapshot.Sensors?.Count ?? 0,
                snapshot.Seconds, snapshot.SettingsVerified, snapshot.SensorsVerified);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new McpException(
                $"{exception.Message} Ask the user to start this AI client from an administrator terminal, or to run "
                + "\"rigprobe snapshot\" there and save the file into the snapshot folder.");
        }
        catch (Exception exception) when (exception is not McpException)
        {
            // The client hides the text of every other exception, and a failed Windows call must be explained too.
            throw new McpException(exception.Message);
        }
        finally
        {
            _measuring.Release();
        }
    }

    [McpServerTool(Name = "find_settings", Title = "Find BIOS settings", ReadOnly = true, OpenWorld = false)]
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
            .Where(s => s.Path.Append(s.Name).Any(part => part.Contains(text, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => s.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(s => (s.Variable, s.Offset))
            .ToList();

        return new FoundSettings(
            found.Count,
            [.. found.Take(MaxResults).Select(s => new FoundSetting(s.Name, s.Path, s.Value, s.Label, includeHelp ? s.Help : null))],
            source.SettingsVerified);
    }

    [McpServerTool(Name = "read_sensors", Title = "Read sensors from a snapshot", ReadOnly = true, OpenWorld = false)]
    [Description("Returns sensor readings from a snapshot: minimum, average and maximum. Without text it returns CPU and GPU load "
        + "and the main voltages, power, temperatures and clocks.")]
    public FoundSensors ReadSensors(
        [Description("Snapshot name from list_snapshots.")] string snapshot,
        [Description("Part of a device, type or sensor name, for example Voltage, P-Core or 990 PRO.")] string? text = null)
    {
        var source = folder.Load(snapshot);
        if (source.Sensors is not { } sensors)
            throw new McpException($"Snapshot \"{snapshot}\" has no sensors.");

        var found = string.IsNullOrWhiteSpace(text)
            ? MainSensors.SelectLoads(sensors).Concat(MainSensors.Select(sensors))
            : sensors.Where(s => $"{s.Device}\n{s.Type}\n{s.Name}".Contains(text, StringComparison.OrdinalIgnoreCase));

        return new FoundSensors(source.Seconds, [.. found], source.SensorsVerified);
    }

    [McpServerTool(Name = "compare_snapshots", Title = "Compare two snapshots", ReadOnly = true, OpenWorld = false)]
    [Description("Shows what changed between two snapshots: BIOS settings, hardware, load and average readings. "
        + "It does not prove that a setting caused a change. Read the warnings first.")]
    public Comparison CompareSnapshots(
        [Description("Name of the earlier snapshot.")] string before,
        [Description("Name of the later snapshot.")] string after,
        [Description("Return every changed sensor instead of the main ones.")] bool allSensors = false)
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

        return new Comparison(
            warnings,
            diff.Settings?.Select(c => new ChangedSetting(c.After.Name, c.After.Path, Describe(c.Before), Describe(c.After))).ToList(),
            diff.Pc,
            ToChanges(diff.Loads),
            ToChanges(allSensors ? diff.Sensors : diff.MainSensors));
    }

    [McpServerTool(Name = "read_hardware", Title = "Read memory, PCI Express and displays", ReadOnly = true, OpenWorld = false)]
    [Description("Reads memory modules and their speed, PCI Express links, and displays right now. Needs no administrator rights. "
        + "Graphics cards lower the PCI Express generation at idle.")]
    public PcInfo ReadHardware() => readPc();

    private static List<ChangedSensor>? ToChanges(IEnumerable<SensorChange>? changes) =>
        changes?.Select(c => new ChangedSensor(
            c.After.Device, c.After.Type, c.After.Name, c.After.Unit, c.Before.Average, c.After.Average)).ToList();

    private static string Describe(SnapshotSetting setting) =>
        setting.Label is null ? $"{setting.Value}" : $"{setting.Label} ({setting.Value})";
}
