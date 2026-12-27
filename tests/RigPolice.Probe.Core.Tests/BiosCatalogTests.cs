using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Tests;

public sealed class BiosCatalogTests
{
    private const int MaxTotalBytes = 2 * 1024 * 1024;
    private static readonly DateTime FirstDate = new(2025, 1, 1);
    private static readonly string[] Sockets = ["AM5", "LGA1700", "LGA1851"];

    private sealed record TestedImage(string Catalog, string BiosVersion, string BiosDate);

    [Fact]
    public void Every_file_is_embedded_and_the_catalog_stays_small()
    {
        var files = Directory.GetFiles(Path.Combine(Root(), "catalog"), "*.json", SearchOption.AllDirectories);

        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.Matches(@"\A(msi|asus|asrock|gigabyte)/[a-z0-9-]+\.json\z",
            Path.GetRelativePath(Path.Combine(Root(), "catalog"), f).Replace('\\', '/')));
        Assert.Equal(files.Length, BiosCatalog.Embedded.Boards.Count);
        Assert.InRange(files.Sum(f => new FileInfo(f).Length), 1, MaxTotalBytes);
    }

    [Fact]
    public void Entries_follow_the_rules()
    {
        Assert.All(BiosCatalog.Embedded.Boards, board =>
        {
            Assert.Contains(board.Socket, Sockets);
            Assert.NotEmpty(board.Images);
            var domain = BiosCatalog.FindDomain(board.Vendor);
            Assert.NotNull(domain);
            Assert.All(board.Images, image =>
            {
                Assert.Equal("https", image.Url.Scheme);
                Assert.EndsWith($".{domain}", image.Url.Host);
                Assert.EndsWith(".zip", image.Url.AbsolutePath, StringComparison.OrdinalIgnoreCase);
                Assert.Empty(image.Url.Query);
                Assert.Matches(@"\A[0-9a-f]{64}\z", image.Sha256);
                Assert.True(DateTime.ParseExact(image.Date, "MM/dd/yyyy", CultureInfo.InvariantCulture) >= FirstDate);
            });
        });

        var keys = BiosCatalog.Embedded.Boards.SelectMany(b => b.Images.Select(i =>
            $"{b.Vendor}|{BoardInfo.GetModelKey(b.Model)}|{i.Version}".ToUpperInvariant())).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Tested_images_are_in_the_catalog()
    {
        var tested = JsonSerializer.Deserialize<TestedImage[]>(
            File.ReadAllText(Path.Combine(Root(), "tests", "RigPolice.Probe.Core.Tests", "bios-images.json")), JsonSerializerOptions.Web)!;

        Assert.All(tested, image =>
        {
            var board = JsonSerializer.Deserialize<CatalogBoard>(
                File.ReadAllText(Path.Combine(Root(), "catalog", image.Catalog)), JsonSerializerOptions.Web)!;
            Assert.Contains(board.Images, i => i.Version == image.BiosVersion && i.Date == image.BiosDate);
        });
    }

    private static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
}
