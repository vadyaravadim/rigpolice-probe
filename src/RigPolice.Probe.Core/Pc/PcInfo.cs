using System.Globalization;
using System.Text.Json.Serialization;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Pc;

/// <param name="RatedSpeed">MT/s that the module reports to the BIOS. Often the base speed, not the XMP or EXPO one.</param>
/// <param name="Speed">MT/s that the memory runs at.</param>
public sealed record MemoryModule(
    string Slot, [property: JsonRequired] double SizeGb, string Type, string Manufacturer, string PartNumber, int? RatedSpeed, int? Speed, double? Voltage);

/// <summary>A PCI Express device. The link is the slowest one between the device and the CPU or chipset.</summary>
/// <param name="Generation">Current generation. Graphics cards lower it at idle to save power.</param>
/// <param name="MaxGeneration">What the device itself supports.</param>
/// <param name="DriverVersion">Version of the installed driver package. Null when Windows reports none.</param>
/// <param name="DriverDate">Date on the driver package.</param>
public sealed record PcieDevice(string Kind, string Name, [property: JsonRequired] int Generation, [property: JsonRequired] int Lanes,
    [property: JsonRequired] int MaxGeneration, [property: JsonRequired] int MaxLanes, string? DriverVersion = null, DateOnly? DriverDate = null)
{
    /// <summary>The version with the day of the driver package in the ISO calendar, or null when Windows reports no driver.</summary>
    public string? DriverDescription() => DriverVersion is { } version
        ? version + (DriverDate is { } date ? $" ({date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})" : "")
        : null;
}

/// <param name="MaxRefreshRate">The highest rate Windows offers at the current resolution.</param>
public sealed record Display(string Name, [property: JsonRequired] int Width, [property: JsonRequired] int Height, [property: JsonRequired] double RefreshRate,
    [property: JsonRequired] int MaxRefreshRate);

/// <summary>What Windows knows about the hardware. Serial numbers are left out on purpose.</summary>
public sealed record PcInfo(
    IReadOnlyList<MemoryModule> Memory, IReadOnlyList<PcieDevice> Pcie, IReadOnlyList<Display> Displays)
{
    [SupportedOSPlatform("windows")]
    public static PcInfo Read() => new(SmbiosMemory.Read(), PcieReader.Read(), DisplayReader.Read());
}
