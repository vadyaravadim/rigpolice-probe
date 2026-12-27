using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RigPolice.Probe.Core.Firmware;

public enum BoardStatus
{
    Untested,
    Menus,
    Verified,
    Wrong,
}

public sealed record TestedBoard(
    string Id, string Vendor, string Model, string Bios, BoardStatus Settings, BoardStatus Sensors)
{
    public string? Revision { get; init; }

    public Uri? Report { get; init; }
}

/// <summary>Boards where the settings Probe reads were compared with the BIOS menu.</summary>
public static class VerifiedBoards
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        NewLine = "\n",
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter<BoardStatus>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static IReadOnlyList<TestedBoard> All { get; } = ReadEmbedded();

    public static bool Contains(string? board) => board is not null && All.Any(b =>
        b.Settings == BoardStatus.Verified && BoardInfo.GetModelKey(b.Model) == BoardInfo.GetModelKey(board.Trim()));

    private static TestedBoard[] ReadEmbedded()
    {
        using var stream = typeof(VerifiedBoards).Assembly.GetManifestResourceStream("boards.json")!;
        return JsonSerializer.Deserialize<TestedBoard[]>(stream, JsonOptions)
            ?? throw new InvalidDataException("boards.json is empty.");
    }
}
