using System.Diagnostics;
using System.IO.Compression;
using RigPolice.Probe.Cli;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public sealed class InitTests : IDisposable
{
    private const string MsiUrl = "https://download.msi.com/bos_exe/mb/7E13v1C.zip";
    private static readonly byte[] Image = Pad(TestImage.Smbios("MAG B760M MORTAR WIFI II (MS-7E13)", "1.C0"));
    private static readonly byte[] AsrockImage = Pad(TestImage.Smbios("Z790 Steel Legend WiFi", "5.27"));
    private static readonly BoardInfo Msi =
        new("Micro-Star International Co., Ltd.", "MAG B760M MORTAR II (MS-7E13)", "1.C0", "08/25/2026");
    private static readonly BoardInfo Asrock = new("ASRock", "Z790 Steel Legend WiFi", "23.01", "08/25/2026");

    private readonly string _root = Directory.CreateTempSubdirectory("rigprobe-tests-").FullName;
    private readonly string _path, _downloads;
    private readonly List<string> _opened = [];

    public InitTests()
    {
        _path = Directory.CreateDirectory(Path.Combine(_root, "bios")).FullName;
        _downloads = Directory.CreateDirectory(Path.Combine(_root, "Downloads")).FullName;
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("Micro-Star International Co., Ltd.", "MAG B760M MORTAR II (MS-7E13)", "https://www.msi.com/Motherboard/MAG-B760M-MORTAR-II/support#bios")]
    [InlineData("Micro-Star International Co., Ltd.", "../x (MS-7E13)", "https://www.msi.com/support/download")]
    [InlineData("ASUSTeK COMPUTER INC.", "ROG STRIX Z790-E GAMING WIFI", "https://www.asus.com/supportonly/ROG%20STRIX%20Z790-E%20GAMING%20WIFI/HelpDesk_BIOS/")]
    [InlineData("ASRock", "Z790 Steel Legend WiFi", "https://www.asrock.com/support/index.asp?cat=BIOS")]
    [InlineData("Gigabyte Technology Co., Ltd.", "B650 AORUS ELITE AX", "https://www.gigabyte.com/Support/Consumer/Download")]
    [InlineData("Other", "Board", null)]
    public void Support_page_follows_from_the_board(string vendor, string model, string? page) =>
        Assert.Equal(page, BiosSetup.FindSupportPage(new(vendor, model, "1", "08/25/2026"))?.AbsoluteUri);

    [Theory]
    [InlineData("")]
    [InlineData("n\n")]
    [InlineData("\n")]
    public void Browser_is_not_opened_without_consent(string answer)
    {
        Download("7E13v1C.zip", ("E7E13IMS.1C0", Image));

        var (path, output) = Ensure(Msi, answer, Catalog(Msi, MsiUrl));

        Assert.Null(path);
        Assert.Contains(MsiUrl, output);
        Assert.Empty(_opened);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Fact]
    public void Downloaded_image_is_imported_once_and_then_reused()
    {
        Download("7E13v1C (1).zip", ("7E13v1C/readme.txt", [1, 2, 3]), ("7E13v1C/E7E13IMS.1C0", Image));
        File.WriteAllText(Path.Combine(_downloads, "private.zip"), "Not a BIOS.");
        File.SetCreationTimeUtc(Path.Combine(_downloads, "private.zip"), DateTime.UtcNow.AddHours(-1));

        var (path, output) = Ensure(Msi, "y\n\n", Catalog(Msi, MsiUrl));
        var (again, _) = Ensure(Msi, "", Catalog(Msi, MsiUrl));

        var file = Path.Combine(_path, "E7E13IMS.1C0");
        Assert.Equal((file, file), (path, again));
        Assert.Equal([MsiUrl], _opened);
        Assert.Equal(Image, File.ReadAllBytes(file));
        Assert.DoesNotContain("private.zip", output);
        Assert.Equal(2, Directory.GetFiles(_downloads).Length);
    }

    [Fact]
    public void Catalog_image_from_the_support_page_is_found_under_another_name()
    {
        Download("renamed.zip", ("E7E13IMS.1C0", Image));

        var (path, output) = Ensure(Msi, "y\n\n", Catalog(Msi, MsiUrl));

        Assert.Equal(Path.Combine(_path, "E7E13IMS.1C0"), path);
        Assert.Contains("https://www.msi.com/Motherboard/MAG-B760M-MORTAR-II/support#bios", output);
        Assert.Equal([MsiUrl], _opened);
    }

    [Theory]
    [InlineData("7E13v1C.zip", true)]
    [InlineData("old.zip", false)]
    public void Earlier_download_is_used_only_under_the_catalog_name(string name, bool expected)
    {
        Download(name, ("E7E13IMS.1C0", Image));
        File.SetCreationTimeUtc(Path.Combine(_downloads, name), DateTime.UtcNow.AddDays(-1));

        var (path, _) = Ensure(Msi, "y\n\nn\n", Catalog(Msi, MsiUrl));

        Assert.Equal(expected, path is not null);
    }

    [Fact]
    public void Unfinished_download_can_be_tried_again()
    {
        var elsewhere = Path.Combine(_root, "other folder.zip");
        File.WriteAllBytes(elsewhere, Zip(("E7E13IMS.1C0", Image)));

        var (path, output) = Ensure(Msi, $"y\n\n\"{elsewhere}\"\n", Catalog(Msi, MsiUrl));

        Assert.Equal(Path.Combine(_path, "E7E13IMS.1C0"), path);
        Assert.Contains("that folder yet", output);
    }

    [Fact]
    public void Version_outside_the_catalog_uses_the_support_page_and_recent_downloads()
    {
        Download("anything.zip", ("E7E13IMS.1C0", Image));

        var (path, _) = Ensure(Msi, "y\n\n", new BiosCatalog([]));

        Assert.Equal(Path.Combine(_path, "E7E13IMS.1C0"), path);
        Assert.Equal(["https://www.msi.com/Motherboard/MAG-B760M-MORTAR-II/support#bios"], _opened);
    }

    [Theory]
    [InlineData("12/01/2026", false)]
    [InlineData("08/25/2026", true)]
    public void Image_of_another_date_or_checksum_is_not_imported(string date, bool otherChecksum)
    {
        Download("7E13v1C.zip", ("E7E13IMS.1C0", Image));
        var board = Msi with { BiosDate = date };

        var (path, output) = Ensure(board, "y\n\nn\n", Catalog(board, MsiUrl, otherChecksum ? new string('0', 64) : null));

        Assert.Null(path);
        Assert.Contains("There is no image of BIOS 1.C0", output);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Fact]
    public void Damaged_download_is_reported()
    {
        File.WriteAllText(Path.Combine(_downloads, "7E13v1C.zip"), "Half a file.");

        var (path, output) = Ensure(Msi, "y\n\nn\n", Catalog(Msi, MsiUrl));

        Assert.Null(path);
        Assert.Contains($"{Path.Combine(_downloads, "7E13v1C.zip")}: ", output);
    }

    [Fact]
    public void Existing_file_with_the_same_name_is_kept()
    {
        var file = Path.Combine(_path, "E7E13IMS.1C0");
        File.WriteAllText(file, "Mine.");
        Download("7E13v1C.zip", ("E7E13IMS.1C0", Image));

        var (path, output) = Ensure(Msi, "y\n\nn\n", Catalog(Msi, MsiUrl));

        Assert.Null(path);
        Assert.Contains($"{file} already exists", output);
        Assert.Equal("Mine.", File.ReadAllText(file));
    }

    [Fact]
    public void Image_that_another_import_has_just_saved_is_used()
    {
        var file = Path.Combine(_path, "E7E13IMS.1C0");
        Download("7E13v1C.zip", ("E7E13IMS.1C0", Image));

        var (path, output) = Ensure(Msi, "y\n\nn\n", Catalog(Msi, MsiUrl), onOpen: () => File.WriteAllBytes(file, Image));

        Assert.Equal(file, path);
        Assert.DoesNotContain("already exists", output);
        Assert.Equal(Image, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Snapshot_does_not_replace_the_output_file()
    {
        var file = Path.Combine(_path, "before.json");
        File.WriteAllText(file, "old");

        var (exitCode, error) = await Run("snapshot", Path.Combine(_path, "missing.rom"), "--output", file);

        Assert.Equal(1, exitCode);
        Assert.Contains($"{file} already exists", error);
        Assert.Equal("old", File.ReadAllText(file));
    }

    [Fact]
    public void File_that_appears_during_the_measurement_is_kept()
    {
        var file = Path.Combine(_path, "before.json");
        var lockName = $@"Local\{Guid.NewGuid()}";

        Assert.Throws<IOException>(() => SnapshotCommands.SaveNew(
            () =>
            {
                File.WriteAllText(file, "old");
                return Snapshot.Create(Msi);
            },
            file, lockName));

        Assert.Equal("old", File.ReadAllText(file));
    }

    [Fact]
    public void Snapshot_holds_the_lock_only_while_it_is_taken()
    {
        var lockName = $@"Local\{Guid.NewGuid()}";

        SnapshotCommands.SaveNew(
            () =>
            {
                Assert.Throws<InvalidOperationException>(() => Measurement.Start(lockName));
                return Snapshot.Create(Msi);
            },
            Path.Combine(_path, "before.json"), lockName);

        Measurement.Start(lockName).Dispose();
    }

    [Theory]
    [InlineData("snapshot", "missing.rom")]
    [InlineData("sensors")]
    public async Task Command_is_refused_while_another_measurement_runs(params string[] command)
    {
        using var other = new Mutex(false, Measurement.LockName, out _);

        var (exitCode, error) = await Run([.. command, "--output", Path.Combine(_path, "new.json")]);

        Assert.Equal(1, exitCode);
        Assert.Contains("Another Probe measurement is running", error);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Fact]
    public void Board_of_an_unknown_vendor_gets_the_manual_way()
    {
        var (path, output) = Ensure(Msi with { Vendor = "Other" }, "y\n", new BiosCatalog([]));

        Assert.Null(path);
        Assert.Contains($"into {_path}", output);
        Assert.Empty(_opened);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void Asrock_image_needs_the_catalog_or_permission(bool isKnown, bool allowed, bool expected)
    {
        Download("Z790.zip", ("Z790.ROM", AsrockImage));

        var (path, output) = Ensure(Asrock, "y\n\n",
            isKnown ? Catalog(Asrock, "https://download.asrock.com/Z790.zip") : new BiosCatalog([]), allowed);

        Assert.Equal(expected, path is not null);
        Assert.Single(Directory.GetFiles(_path));
        Assert.Equal(!expected, output.Contains("--allow-unknown-version"));
    }

    [Theory]
    [InlineData("Z790 Steel Legend WiFi")]
    [InlineData("Default string")]
    public void Same_date_image_with_another_checksum_does_not_count(string model)
    {
        File.WriteAllBytes(Path.Combine(_path, "other.rom"), Pad(TestImage.Smbios(model, "5.26")));
        Download("Z790.zip", ("right.rom", AsrockImage));

        var (path, _) = Ensure(Asrock, "y\n\n", Catalog(Asrock, "https://download.asrock.com/Z790.zip"));

        Assert.Equal(Path.Combine(_path, "right.rom"), path);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void Snapshot_asks_only_when_a_person_can_answer_and_it_helps(bool redirected, bool administrator, bool expected) =>
        Assert.Equal(expected, SnapshotCommands.CanAsk(redirected, administrator));

    [Fact]
    public void Asrock_image_of_another_board_is_not_imported_even_with_permission()
    {
        Download("other.zip", ("other.rom", Pad(TestImage.Smbios("B650 Steel Legend WiFi", "5.27"))));

        var (path, _) = Ensure(Asrock, "y\n\nn\n", new BiosCatalog([]), allowed: true);

        Assert.Null(path);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Own_image_that_differs_from_the_catalog_needs_permission(bool allowed)
    {
        var file = Path.Combine(_path, "own.rom");
        File.WriteAllBytes(file, AsrockImage);
        var catalog = Catalog(Asrock, "https://download.asrock.com/Z790.zip", new string('0', 64));

        Assert.Equal(allowed ? file : null, new BiosFolder(_path, allowed, catalog).Find(Asrock).Path);
    }

    [Theory]
    [InlineData("MAG B650 TOMAHAWK WIFI (MS-7D75)", "1.C0")]
    [InlineData("MAG B760M MORTAR II (MS-7E13)", "1.B0")]
    public void Outside_the_catalog_another_board_or_version_is_skipped_for_the_right_one(string model, string version)
    {
        Download("right.zip", ("E7E13IMS.1C0", Image));
        Download("newer.zip", ("other.rom", Pad(TestImage.Smbios(model, version))));
        File.SetCreationTimeUtc(Path.Combine(_downloads, "newer.zip"), DateTime.UtcNow.AddHours(2));

        var (path, _) = Ensure(Msi, "y\n\n", new BiosCatalog([]));

        Assert.Equal(Path.Combine(_path, "E7E13IMS.1C0"), path);
        Assert.Single(Directory.GetFiles(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Image_of_another_board_in_the_folder_is_not_used(bool allowed)
    {
        File.WriteAllBytes(Path.Combine(_path, "other.rom"), Pad(TestImage.Smbios("MAG B650 TOMAHAWK WIFI (MS-7D75)", "1.C0")));
        Download("right.zip", ("E7E13IMS.1C0", Image));

        var (path, _) = Ensure(Msi, "y\n\n", new BiosCatalog([]), allowed);

        Assert.Equal(Path.Combine(_path, "E7E13IMS.1C0"), path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Image_that_does_not_state_its_board_needs_permission_and_is_not_imported(bool allowed)
    {
        var image = Pad(TestImage.Smbios("Default string", "5.27"));
        Download("Z790.zip", ("Z790.ROM", image));

        Assert.Null(Ensure(Asrock, "y\n\nn\n", new BiosCatalog([]), allowed).Path);

        var file = Path.Combine(_path, "own.rom");
        File.WriteAllBytes(file, image);
        Assert.Equal(allowed ? file : null, Ensure(Asrock, "", new BiosCatalog([]), allowed).Path);
    }

    [Fact]
    public void Missing_downloads_folder_is_not_an_error()
    {
        Directory.Delete(_downloads);

        var (path, output) = Ensure(Msi, "y\n\nn\n", Catalog(Msi, MsiUrl));

        Assert.Null(path);
        Assert.Contains("that folder yet", output);
    }

    [Fact]
    public void Last_two_snapshots_are_compared_from_older_to_newer()
    {
        var folder = new SnapshotFolder(_path);
        Assert.Throws<InvalidDataException>(() => folder.FindLastTwo());
        foreach (var (name, day) in new[] { ("before 1.2", 2), ("c", 1), ("a", 3) })
        {
            var file = Path.Combine(_path, $"{name}.json");
            Snapshot.Create(Msi).Save(file);
            File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
        }

        Assert.Equal((Path.Combine(_path, "before 1.2.json"), Path.Combine(_path, "a.json")), folder.FindLastTwo());
    }

    private static async Task<(int ExitCode, string Error)> Run(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "rigprobe.exe"), arguments)
        {
            RedirectStandardError = true,
        })!;
        var error = await process.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        return (process.ExitCode, error);
    }

    private static byte[] Pad(byte[] smbios) => [.. TestImage.Create(smbios, 300, 110), .. new byte[1024 * 1024]];

    private void Download(string name, params (string Name, byte[] Content)[] files)
    {
        var file = Path.Combine(_downloads, name);
        File.WriteAllBytes(file, Zip(files));
        File.SetCreationTimeUtc(file, DateTime.UtcNow.AddHours(1));
    }

    private (string? Path, string Output) Ensure(BoardInfo board, string answers, BiosCatalog catalog, bool allowed = false, Action? onOpen = null)
    {
        var output = new StringWriter();
        var setup = new BiosSetup(
            _path, _downloads, allowed, catalog, page =>
            {
                _opened.Add(page.AbsoluteUri);
                onOpen?.Invoke();
            }, new StringReader(answers), output);
        return (setup.Ensure(board), output.ToString());
    }

    private static BiosCatalog Catalog(BoardInfo board, string url, string? sha256 = null) =>
        new([new CatalogBoard(board.Vendor!, board.Model!.Replace("MORTAR II", "MORTAR WIFI II"), "AM5",
            [new CatalogImage(board.BiosVersion!, board.BiosDate!, new Uri(url), sha256 ?? BiosCatalog.Hash(board == Asrock ? AsrockImage : Image))])]);

    private static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            foreach (var (name, content) in files)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        return stream.ToArray();
    }
}
