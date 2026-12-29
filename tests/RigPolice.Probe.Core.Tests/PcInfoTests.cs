using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public class PcInfoTests
{
    private static readonly MemoryModule Module = new("DIMMA2", 32, "DDR5", "A-DATA", "AX5U6400", 4800, 6400, 1.4);
    private static readonly PcieDevice Card = new("Graphics", "RX 7800 XT", 4, 16, 4, 16);
    private static readonly PcieDevice CardWithDriver = Card with { DriverVersion = "32.0.32031.5009", DriverDate = new DateOnly(2026, 12, 13) };
    private static readonly Display Monitor = new("AW2725", 2560, 1440, 359.98, 360);

    [Fact]
    public void Reads_modules_and_skips_empty_slots()
    {
        byte[] tables = [.. Structure(1, new byte[4]), .. Memory(0x7FFF, 32768), .. Memory(0, 0), .. Memory(16384, 0), 127, 4, 0, 0, 0, 0];

        var modules = SmbiosMemory.Parse(tables);

        Assert.Equal([new MemoryModule("DIMMA2", 32, "DDR5", "A-DATA", "AX5U6400", 4800, 6400, 1.4), Module with { SizeGb = 16 }], modules);
    }

    [Fact]
    public void Survives_damaged_tables()
    {
        var random = new Random(1);
        for (var i = 0; i < 20_000; i++)
        {
            byte[] tables = [.. Memory(0x7FFF, 32768), .. Memory(16384, 0)];
            for (var j = 0; j < 3; j++)
                tables[random.Next(tables.Length)] = (byte)random.Next(256);
            SmbiosMemory.Parse(tables.AsSpan(0, random.Next(tables.Length + 1)));
        }
    }

    [Fact]
    public void Link_is_the_slowest_on_the_path()
    {
        // The card, its internal switch in a Gen3 x4 slot, and the root port.
        PcieLink[] path = [new(4, 16), new(3, 4), new(3, 4)];

        Assert.Equal(new PcieLink(3, 4), PcieLink.Slowest(path));
        Assert.Equal(new PcieLink(3, 4), PcieLink.Slowest([new(2, 16), new(3, 4), new(3, 8)]));
    }

    [Fact]
    public void Diff_reports_changed_hardware_but_not_the_power_saving_of_a_link()
    {
        var before = Create(new PcInfo([Module], [Card], [Monitor, Monitor]));
        var after = Create(new PcInfo([Module with { Speed = 4800, Voltage = 1.1 }], [Card with { Generation = 1 }],
            [Monitor, Monitor with { RefreshRate = 60 }]));

        Assert.Equal(
            [
                new PcChange("Memory DIMMA2", "32 GB DDR5 AX5U6400, 6400 MT/s, 1.4 V", "32 GB DDR5 AX5U6400, 4800 MT/s, 1.1 V"),
                new PcChange("Display AW2725 #2", "2560x1440, 359.98 Hz", "2560x1440, 60 Hz"),
            ],
            SnapshotDiff.Compare(before, after).Pc!);
    }

    [Fact]
    public void Diff_keeps_the_driver_date_in_the_iso_calendar_in_every_locale()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");

            Assert.Equal(
                [new PcChange("PCIe RX 7800 XT", "x16", "x16, driver 32.0.32031.5009 (2026-12-13)")],
                SnapshotDiff.Compare(Create(new PcInfo([], [Card], [])), Create(new PcInfo([], [CardWithDriver], []))).Pc!);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Diff_reports_a_driver_update()
    {
        Assert.Equal(
            [new PcChange("PCIe RX 7800 XT", "x16", "x16, driver 32.0.32031.5009 (2026-12-13)")],
            SnapshotDiff.Compare(Create(new PcInfo([], [Card], [])), Create(new PcInfo([], [CardWithDriver], []))).Pc!);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Driver_date_is_the_utc_day_windows_stores()
    {
        var fileTime = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(fileTime, new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc).ToFileTime());

        Assert.Equal(new DateOnly(2026, 12, 13), PcieReader.ParseDriverDate(fileTime));
        Assert.Null(PcieReader.ParseDriverDate(new byte[8]));
        Assert.Null(PcieReader.ParseDriverDate(fileTime[..4]));
        BinaryPrimitives.WriteInt64LittleEndian(fileTime, long.MaxValue);
        Assert.Null(PcieReader.ParseDriverDate(fileTime));
        BinaryPrimitives.WriteInt64LittleEndian(fileTime, -1);
        Assert.Null(PcieReader.ParseDriverDate(fileTime));
        Assert.Null(PcieReader.ParseDriverDate([.. fileTime, 0]));
        var last = DateTime.MaxValue.ToFileTimeUtc();
        BinaryPrimitives.WriteInt64LittleEndian(fileTime, last);
        Assert.Equal(DateOnly.MaxValue, PcieReader.ParseDriverDate(fileTime));
        BinaryPrimitives.WriteInt64LittleEndian(fileTime, last + 1);
        Assert.Null(PcieReader.ParseDriverDate(fileTime));
        BinaryPrimitives.WriteInt64LittleEndian(fileTime, new DateTime(2026, 12, 13, 21, 30, 0, DateTimeKind.Utc).ToFileTime());
        Assert.Equal(new DateOnly(2026, 12, 13), PcieReader.ParseDriverDate(fileTime));
    }

    [Fact]
    public void A_snapshot_without_a_driver_loads_and_a_read_driver_survives_saving()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path,
                """{"formatVersion":1,"board":{"model":"X"},"pc":{"memory":[],"pcie":[{"kind":"Graphics","name":"RX 7800 XT","generation":4,"lanes":16,"maxGeneration":4,"maxLanes":16}],"displays":[]} }""");
            Assert.Equal(Card, Assert.Single(Snapshot.Load(path).Pc!.Pcie));

            Create(new PcInfo([], [CardWithDriver], [])).Save(path);
            Assert.Equal(CardWithDriver, Assert.Single(Snapshot.Load(path).Pc!.Pcie));
            var json = File.ReadAllText(path);
            Assert.Contains("\"driverVersion\": \"32.0.32031.5009\"", json);
            Assert.Contains("\"driverDate\": \"2026-12-13\"", json);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Diff_reports_removed_hardware()
    {
        var change = Assert.Single(SnapshotDiff.Compare(
            Create(new PcInfo([Module], [], [])), Create(new PcInfo([], [], []))).Pc!);

        Assert.Null(change.After);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"pcie":[],"displays":[]}""")]
    [InlineData("""{"memory":[],"displays":[]}""")]
    [InlineData("""{"memory":[],"pcie":[]}""")]
    public void Diff_leaves_out_hardware_when_a_list_was_removed_by_hand(string pc)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""{"formatVersion":1,"board":{"model":"X"},"pc":{{pc}} }""");
            var trimmed = Snapshot.Load(path);
            var full = Create(new PcInfo([Module], [Card], [Monitor]));

            Assert.Null(SnapshotDiff.Compare(trimmed, full).Pc);
            Assert.Null(SnapshotDiff.Compare(full, trimmed).Pc);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Snapshot Create(PcInfo pc) => Snapshot.Create(new BoardInfo("MSI", "Board", "1", "01/01/2026"), pc: pc);

    private static byte[] Memory(ushort size, uint extendedSize)
    {
        var data = new byte[0x28 - 4];
        void Set(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset - 4), value);

        Set(0x0C, size);
        data[0x10 - 4] = 1;
        data[0x12 - 4] = 0x22;
        Set(0x15, 4800);
        data[0x17 - 4] = 2;
        data[0x18 - 4] = 3; // The serial number, which must not appear anywhere.
        data[0x1A - 4] = 4;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x1C - 4), extendedSize);
        Set(0x20, 6400);
        Set(0x26, 1400);
        return Structure(17, data, "DIMMA2\0A-DATA\0SERIAL123\0AX5U6400  \0"u8);
    }

    private static byte[] Structure(byte type, byte[] data, ReadOnlySpan<byte> texts = default) =>
        [type, (byte)(data.Length + 4), 0, 0, .. data, .. texts.IsEmpty ? "\0"u8 : texts, 0];
}
