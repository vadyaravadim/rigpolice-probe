using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public class SnapshotTests
{
    private static readonly BoardInfo Board = new("MSI", "MAG B760M MORTAR II (MS-7E13)", "1.C0", "08/25/2026");

    [Fact]
    public void Finds_changed_settings_once()
    {
        // Two menus show the same stored value.
        var before = Create([Setting("CPU AC LOADLINE", 306, 50), Setting("AC Loadline", 306, 50), Setting("XMP", 10, 1)]);
        var after = Create([Setting("CPU AC LOADLINE", 306, 80), Setting("AC Loadline", 306, 80), Setting("XMP", 10, 1)]);

        var change = Assert.Single(SnapshotDiff.Compare(before, after).Settings!);
        Assert.Equal(("CPU AC LOADLINE", 50, 80), (change.After.Name, change.Before.Value, change.After.Value));
    }

    [Fact]
    public void Does_not_compare_settings_of_different_bios_versions()
    {
        var before = Create([Setting("XMP", 10, 1)]);
        var after = before with { Board = Board with { BiosVersion = "1.D0" } };

        Assert.Null(SnapshotDiff.Compare(before, after).Settings);
    }

    [Fact]
    public void Finds_changed_sensors_with_equal_names()
    {
        var before = Create(null, [Temperature(40), Temperature(50), Temperature(60)]);
        var after = Create(null, [Temperature(40), Temperature(55), Temperature(60)]);

        var diff = SnapshotDiff.Compare(before, after);

        Assert.Null(diff.Settings);
        var change = Assert.Single(diff.Sensors!);
        Assert.Equal((50, 55), (change.Before.Average, change.After.Average));
    }

    [Fact]
    public void Survives_saving_and_loading()
    {
        var path = Path.GetTempFileName();
        try
        {
            var snapshot = Create([Setting("XMP", 10, 1)], [Temperature(40)]);
            snapshot.Save(path);
            var loaded = Snapshot.Load(path);

            Assert.Equal(snapshot.Board, loaded.Board);
            Assert.Equal(snapshot.TakenAt, loaded.TakenAt);
            Assert.Equal(snapshot.Sensors, loaded.Sensors);
            Assert.Empty(SnapshotDiff.Compare(snapshot, loaded).Settings!);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("MAG B760M MORTAR II (MS-7E13)", "true")]
    [InlineData("ROG STRIX Z790-E GAMING WIFI", "false")]
    public void File_says_whether_values_were_verified_on_this_board(string model, string verified)
    {
        var path = Path.GetTempFileName();
        try
        {
            Snapshot.Create(Board with { Model = model }, settings: [], seconds: 3, sensors: []).Save(path);
            var json = File.ReadAllText(path);

            Assert.Contains($"\"settingsVerified\": {verified}", json);
            Assert.Contains($"\"sensorsVerified\": {verified}", json);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"formatVersion":2,"board":{"model":"X"}}""")]
    public void Rejects_other_files(string content)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, content);
            Assert.Throws<InvalidDataException>(() => Snapshot.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Snapshot Create(IReadOnlyList<SnapshotSetting>? settings, IReadOnlyList<SensorSummary>? sensors = null) =>
        Snapshot.Create(Board, seconds: 3, sensors: sensors) with { Settings = settings };

    private static SnapshotSetting Setting(string name, int offset, decimal value) =>
        new(name, ["Setup"], BiosSettingKind.Number, value, null, "", "CpuSetup", offset);

    private static SensorSummary Temperature(double value) =>
        new("SSD", "Temperature", "Temperature", "°C", value, value, value);
}
