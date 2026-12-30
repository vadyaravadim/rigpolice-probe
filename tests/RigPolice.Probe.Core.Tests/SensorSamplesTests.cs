using System.Runtime.Versioning;
using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public class SensorSamplesTests
{
    private const string Mortar = "MAG B760M MORTAR II (MS-7E13)";

    [Theory]
    [InlineData(700, 0, 1000, 2000, 3000)]
    [InlineData(1500, 0, 1500, 3000, 4500)]
    [SupportedOSPlatform("windows")]
    public void Reads_once_a_second_unless_reading_takes_longer(int readMs, params int[] expectedStarts)
    {
        var now = TimeSpan.Zero;
        var waits = 0;
        List<int> starts = [];

        var elapsed = SensorReader.Repeat(3, () => now, time =>
        {
            waits++;
            now += time;
        }, second =>
        {
            Assert.Equal(starts.Count, second);
            starts.Add((int)now.TotalMilliseconds);
            now += TimeSpan.FromMilliseconds(readMs);
        });

        Assert.Equal(expectedStarts, starts);
        Assert.Equal(3, waits);
        Assert.Equal(expectedStarts[^1], elapsed.TotalMilliseconds);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Reads_storage_only_before_and_after_the_measurement()
    {
        var now = TimeSpan.Zero;
        List<string> calls = [];

        var elapsed = SensorReader.Measure<string>(
            () => ["cpu", "ssd"], device => device == "ssd", 2, () => now, time => now += time,
            device =>
            {
                calls.Add($"update {device}");
                now += TimeSpan.FromMilliseconds(device == "ssd" ? 1500 : 400);
            },
            device => calls.Add($"collect {device}"), second => calls.Add($"second {second}"));

        Assert.Equal(
            ["update ssd", "update cpu", "update cpu", "collect cpu", "second 1", "update cpu", "collect cpu", "second 2",
                "update ssd", "collect ssd"], calls);
        Assert.Equal(TimeSpan.FromSeconds(2), elapsed);
    }

    [Fact]
    public void Summarizes_each_sensor()
    {
        var samples = new SensorSamples();
        foreach (var value in new double?[] { 1.2, null, 1.3, double.NaN, 1.1 })
            samples.Add("/lpc/0/voltage/2", "NCT6687D", "Voltage", "Vcore", "V", value);

        Assert.Equal([new SensorSummary("NCT6687D", "Voltage", "Vcore", "V", 1.1, 1.2, 1.3)], samples.Summarize());
    }

    [Fact]
    public void Keeps_sensors_with_equal_names_apart()
    {
        var samples = new SensorSamples();
        samples.Add("/ssd/0", "SSD", "Temperature", "Temperature", "°C", 40);
        samples.Add("/ssd/1", "SSD", "Temperature", "Temperature", "°C", 50);

        Assert.Equal([40, 50], samples.Summarize().Select(s => s.Average));
    }

    [Fact]
    public void Omits_sensors_without_values()
    {
        var samples = new SensorSamples();
        samples.Add("/fan/1", "Board", "Fan", "Fan #1", "RPM", null);

        Assert.Empty(samples.Summarize());
    }

    [Theory]
    [InlineData("Temperature", "Critical Temperature", 85)]
    [InlineData("Temperature", "P-Core #1 Distance to TjMax", 60)]
    [InlineData("Timing", "tAA (CAS Latency Time)", 16)]
    [InlineData("Temperature", "Composite Temperature", 0)]
    [InlineData("Power", "CPU Platform", 0)]
    public void Omits_constants_and_unreported_values(string type, string name, double value)
    {
        var samples = new SensorSamples();
        samples.Add("/x", "Device", type, name, "", value);

        Assert.Empty(samples.Summarize());
    }

    [Theory]
    [InlineData("Temperature", 0, false)]
    [InlineData("Temperature", -20, false)]
    [InlineData("Voltage", 0, false)]
    [InlineData("Temperature", 45, true)]
    [InlineData("Power", 30, true)]
    [InlineData("Voltage", 1.2, true)]
    public void Keeps_only_the_load_of_a_cpu_that_the_driver_did_not_read(string type, double value, bool wasRead)
    {
        var samples = new SensorSamples();
        samples.Add("/amdcpu/0/load/0", "CPU", "Load", "CPU Core", "%", 5);
        samples.Add("/amdcpu/0/voltage/0", "CPU", "Voltage", "Core (SVI2 TFN)", "V", 1.55f);
        samples.Add("/amdcpu/0/clock/0", "CPU", "Clock", "Core #1", "MHz", 3600);
        samples.Add("/amdcpu/0/other/0", "CPU", type, "Other", "", value);
        samples.Add("/gpu-amd/0/load/0", "GPU", "Load", "GPU Core", "%", 5);
        samples.Add("/gpu-amd/0/temperature/0", "GPU", "Temperature", "GPU Hot Spot", "°C", 50);
        samples.Add("/lpc/nct6687d/0/voltage/4", "Board", "Voltage", "CPU VDD2", "V", 1.1);

        var sensors = samples.Summarize();
        string[] cpu = wasRead ? ["CPU Core", "Core (SVI2 TFN)", "Core #1", "Other"] : ["CPU Core"];
        Assert.Equal([.. cpu, "GPU Core", "GPU Hot Spot", "CPU VDD2"], sensors.Select(s => s.Name));
        Assert.Equal(wasRead, CpuSensors.WereRead(sensors));
    }

    [Theory]
    [InlineData(Mortar, "/lpc/nct6687d/0/voltage/4", "CPU VDD2")]
    [InlineData(Mortar, "/lpc/nct6687d/0/voltage/5", "DIMM")]
    [InlineData("Another board", "/lpc/nct6687d/0/voltage/4", "DIMM")]
    [InlineData(null, "/lpc/nct6687d/0/voltage/4", "DIMM")]
    public void Corrects_names_by_chip_input_on_known_boards(string? board, string id, string expected) =>
        Assert.Equal(expected, KnownBoards.CorrectName(board, id, "DIMM"));

    [Theory]
    [InlineData(Mortar, true, "CPU VDD2", "CPU AUX")]
    [InlineData(Mortar, false, "CPU VDD2", "VRef")]
    [InlineData(Mortar, false)]
    [InlineData("Another board", false, "CPU VDD2", "CPU AUX")]
    public void Sensors_are_verified_only_if_corrected_inputs_were_read(string board, bool expected, params string[] names) =>
        Assert.Equal(expected, KnownBoards.AreVerified(
            board, [.. names.Select(n => new SensorSummary("Nuvoton NCT6687D", "Voltage", n, "V", 1, 1, 1))]));

    [Theory]
    [InlineData(false, 50, SensorProbe.MissingDriver)]
    [InlineData(true, 0, SensorProbe.UnreadableCpu)]
    [InlineData(true, 50, null)]
    public void Tells_why_cpu_sensors_are_missing(bool isDriverInstalled, double temperature, string? expected) =>
        Assert.Equal(expected, SensorProbe.FindProblem(isDriverInstalled,
        [
            new("CPU", "Load", "CPU Total", "%", 1, 1, 1),
            new("CPU", "Temperature", "CPU Package", "°C", temperature, temperature, temperature),
        ]));

    [Theory]
    [InlineData(null, false, "Warning: motherboard sensors are not verified")]
    [InlineData(null, true, "")]
    [InlineData(SensorProbe.UnreadableCpu, false, "Warning: The PawnIO driver is installed")]
    [InlineData(SensorProbe.MissingDriver, false, "")]
    public void Measurement_summary_gives_one_reason_for_missing_or_doubtful_sensors(string? problem, bool isVerified, string expected)
    {
        using var errors = new StringWriter();

        SensorCommands.PrintSummary(new([], problem is null ? [] : [problem]), isVerified, errors);

        Assert.StartsWith(expected, errors.ToString());
        Assert.InRange(errors.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length, 0, expected.Length == 0 ? 0 : 1);
    }
}
