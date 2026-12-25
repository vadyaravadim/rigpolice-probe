using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Core.Tests;

public class SensorSamplesTests
{
    private const string Mortar = "MAG B760M MORTAR II (MS-7E13)";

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
}
