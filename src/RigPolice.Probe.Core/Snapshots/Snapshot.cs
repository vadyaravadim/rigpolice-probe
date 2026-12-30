using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Snapshots;

public sealed record FirmwareDefault([property: JsonRequired] decimal Value, string? Label)
{
    internal static FirmwareDefault? From(BiosSetting setting, decimal? value) =>
        value is { } number ? new FirmwareDefault(number, setting.LabelFor(number)) : null;
}

public sealed record SnapshotSetting(
    string Name,
    IReadOnlyList<string> Path,
    BiosSettingKind Kind,
    [property: JsonRequired] decimal Value,
    string? Label,
    string Help,
    string Variable,
    [property: JsonRequired] int Offset) : ISettingDefinition
{
    public FirmwareDefault? Default { get; init; }
    public FirmwareDefault? ManufacturingDefault { get; init; }
}

public sealed record Reading<T>(IReadOnlyList<T> Values, IReadOnlyList<string> Warnings)
{
    public SensorTiming? Timing { get; init; }

    /// <summary>How many values the source describes, also those that could not be read.</summary>
    public int? Total { get; init; }
}

/// <summary>Facts about one PC at one moment. The JSON form is a contract: a breaking change needs a new version.</summary>
/// <param name="Settings">BIOS settings, or null when they were not read.</param>
/// <param name="Seconds">Requested measuring time. Timing has the real one.</param>
/// <param name="Sensors">Sensors, or null when they were not read.</param>
/// <param name="SettingsVerified">Whether settings were compared with the BIOS menu on this board model. Null when not read.</param>
/// <param name="SensorsVerified">Whether sensors were compared with another program on this board model. Null when not read.</param>
/// <param name="Pc">Memory, PCI Express devices and displays, or null when they were not read.</param>
public sealed record Snapshot(
    int FormatVersion,
    DateTimeOffset? TakenAt,
    BoardInfo Board,
    IReadOnlyList<SnapshotSetting>? Settings,
    int? Seconds,
    IReadOnlyList<SensorSummary>? Sensors,
    bool? SettingsVerified = null,
    bool? SensorsVerified = null,
    PcInfo? Pc = null)
{
    public IntelRapl? IntelRapl { get; init; }
    public SensorTiming? Timing { get; init; }
    public IReadOnlyList<string>? Warnings { get; init; }

    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Written to a file, never into HTML.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static Snapshot Create(
        BoardInfo board,
        Reading<BiosSettingValue>? settings = null,
        int? seconds = null,
        Reading<SensorSummary>? sensors = null,
        PcInfo? pc = null)
    {
        List<string> warnings = [.. settings?.Warnings ?? [], .. sensors?.Warnings ?? []];
        return new(CurrentVersion, DateTimeOffset.Now, board, settings?.Values.Select(ToSnapshot).ToList(), seconds, sensors?.Values,
            settings is null ? null : VerifiedBoards.Contains(board.Model),
            sensors is null ? null : KnownBoards.AreVerified(board.Model, sensors.Values),
            pc)
        {
            Warnings = warnings.Count > 0 ? warnings : null,
            Timing = sensors?.Timing,
        };
    }

    public void Save(string path, FileMode mode = FileMode.Create)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        using var stream = new FileStream(path, mode, FileAccess.Write);
        stream.Write(json);
    }

    /// <exception cref="InvalidDataException">The file is not a snapshot of a known version.</exception>
    public static Snapshot Load(string path)
    {
        Snapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{path} is not a snapshot: {exception.Message}", exception);
        }

        if (snapshot is not { Board: not null, FormatVersion: CurrentVersion })
            throw new InvalidDataException($"{path} is not a snapshot of version {CurrentVersion}.");
        if (snapshot.FindMissingValue() is { } missing)
            throw new InvalidDataException($"{path} is damaged: {missing} is missing.");

        return snapshot;
    }

    private string? FindMissingValue()
    {
        return Find("settings", Settings, s =>
                s.Name is null ? "name" : s.Path is null || s.Path.Contains(null!) ? "path" : s.Variable is null ? "variable" : null)
            ?? Find("sensors", Sensors, s =>
                s.Device is null ? "device" : s.Type is null ? "type" : s.Name is null ? "name" : s.Unit is null ? "unit" : null)
            ?? Find("warnings", Warnings, _ => null)
            ?? Find("pc.memory", Pc?.Memory, _ => null)
            ?? Find("pc.pcie", Pc?.Pcie, d => d.Kind is null ? "kind" : d.Name is null ? "name" : null)
            ?? Find("pc.displays", Pc?.Displays, d => d.Name is null ? "name" : null);

        static string? Find<T>(string list, IReadOnlyList<T>? items, Func<T, string?> findField) => items?
            .Select((item, index) => item is null ? $"{list}[{index}]"
                : findField(item) is { } field ? $"{list}[{index}].{field}" : null)
            .FirstOrDefault(missing => missing is not null);
    }

    private static SnapshotSetting ToSnapshot(BiosSettingValue value) => new(
        value.Setting.Name, value.Setting.Path, value.Setting.Kind, value.Value, value.Label, value.Setting.Help,
        value.Setting.Location.Variable, value.Setting.Location.Offset)
    {
        Default = FirmwareDefault.From(value.Setting, value.Setting.DefaultValue),
        ManufacturingDefault = FirmwareDefault.From(value.Setting, value.Setting.ManufacturingDefaultValue),
    };
}
