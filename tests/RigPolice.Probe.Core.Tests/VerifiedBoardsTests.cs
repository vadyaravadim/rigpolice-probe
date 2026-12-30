using System.Runtime.CompilerServices;
using System.Text.Json;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Tests;

public sealed class VerifiedBoardsTests
{
    private static readonly string[] Vendors = ["ASRock", "ASUS", "Gigabyte", "MSI"];

    [Fact]
    public void Entries_follow_the_rules()
    {
        Assert.All(VerifiedBoards.All, board =>
        {
            Assert.Matches(@"\A[a-z0-9]+(-[a-z0-9]+)*\z", board.Id);
            Assert.Contains(board.Vendor, Vendors);
            Assert.All([board.Model, board.Bios, board.Revision ?? "-"], text => Assert.Matches(@"\A\S(.*\S)?\z", text));
            Assert.NotEqual(BoardStatus.Untested, board.Settings);
            Assert.NotEqual(BoardStatus.Menus, board.Sensors);
            Assert.Matches(@"\A(https://github\.com/vadyaravadim/rigpolice-probe/issues/[0-9]+)?\z", board.Report?.AbsoluteUri ?? "");
        });

        Assert.Distinct(VerifiedBoards.All.Select(b => b.Id));
        Assert.Distinct(VerifiedBoards.All.Select(b => $"{b.Vendor}|{BoardInfo.GetModelKey(b.Model)}".ToUpperInvariant()));
    }

    [Theory]
    [InlineData("MAG B760M MORTAR II (MS-7E13)", true)]
    [InlineData("MAG B760M MORTAR WIFI II (MS-7E13)", true)]
    [InlineData("Unknown board", false)]
    [InlineData(null, false)]
    public void Finds_a_verified_board_by_its_model(string? model, bool expected) =>
        Assert.Equal(expected, VerifiedBoards.Contains(model));

    [Fact]
    public void Only_verified_settings_count() =>
        Assert.All(VerifiedBoards.All, board => Assert.Equal(board.Settings == BoardStatus.Verified, VerifiedBoards.Contains(board.Model)));

    [Fact]
    public void File_is_written_the_way_the_site_reads_it() =>
        Assert.Equal(
            JsonSerializer.Serialize(VerifiedBoards.All, VerifiedBoards.JsonOptions) + "\n",
            File.ReadAllText(Path.Combine(Root(), "boards.json")).ReplaceLineEndings("\n"));

    [Fact]
    public void README_and_bundle_name_the_boards_with_verified_values()
    {
        var boards = VerifiedBoards.All.Where(b => b.Settings == BoardStatus.Verified).Select(b => $"{b.Vendor} {b.Model}").ToList();
        var count = boards.Count == 1 ? "one board" : $"{boards.Count} boards";
        var claim = $"Values are verified on {count}: {string.Join(", ", boards)}.";
        Assert.Contains($"**{claim}**", File.ReadAllText(Path.Combine(Root(), "README.md")));
        Assert.Contains(claim, File.ReadAllText(Path.Combine(Root(), "mcpb", "manifest.json")));
    }

    [Fact]
    public void Sensor_status_matches_the_boards_that_Probe_knows() =>
        Assert.All(VerifiedBoards.All, board =>
            Assert.Equal(KnownBoards.Contains(board.Model), board.Sensors == BoardStatus.Verified));

    [Fact]
    public void Boards_with_a_checked_image_are_listed()
    {
        using var images = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "tests", "RigPolice.Probe.Core.Tests", "bios-images.json")));
        Assert.All(images.RootElement.EnumerateArray().Select(image => image.GetProperty("board").GetString()!), board =>
            Assert.Contains(VerifiedBoards.All, b =>
                board == $"{b.Vendor} {b.Model}" || board == $"{b.Vendor} {b.Model} (rev. {b.Revision})"));
    }

    private static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
}
