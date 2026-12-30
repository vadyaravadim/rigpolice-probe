using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Cli;

internal sealed record CatalogImage(string Version, string Date, Uri Url, string Sha256);

internal sealed record CatalogBoard(string Vendor, string Model, string Socket, IReadOnlyList<CatalogImage> Images);

internal sealed class BiosCatalog(IReadOnlyList<CatalogBoard> boards)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<BiosCatalog> EmbeddedCatalog = new(ReadEmbedded);

    public static BiosCatalog Embedded => EmbeddedCatalog.Value;

    public IReadOnlyList<CatalogBoard> Boards { get; } = boards;

    public CatalogImage? Find(BoardInfo board) => Boards
        .Where(b => IsSame(b.Vendor, board.Vendor) && IsSame(BoardInfo.GetModelKey(b.Model), BoardInfo.GetModelKey(board.Model ?? "")))
        .SelectMany(b => b.Images)
        .FirstOrDefault(i => IsSame(i.Version, board.BiosVersion) && i.Date == board.BiosDate);

    public bool Confirms(byte[] content, BoardInfo board) =>
        Find(board) is { } image && IsSame(image.Sha256, Hash(content));

    public static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static string? FindDomain(string? vendor) => vendor?.ToUpperInvariant() switch
    {
        { } name when name.StartsWith("MICRO-STAR", StringComparison.Ordinal) => "msi.com",
        { } name when name.StartsWith("ASUS", StringComparison.Ordinal) => "asus.com",
        { } name when name.StartsWith("ASROCK", StringComparison.Ordinal) => "asrock.com",
        { } name when name.StartsWith("GIGABYTE", StringComparison.Ordinal) => "gigabyte.com",
        _ => null,
    };

    private static bool IsSame(string expected, string? actual) =>
        expected.Equals(actual?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static BiosCatalog ReadEmbedded()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return new([.. assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("catalog/", StringComparison.Ordinal))
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                return JsonSerializer.Deserialize<CatalogBoard>(stream, JsonOptions)
                    ?? throw new InvalidDataException($"{name} is empty.");
            })]);
    }
}
