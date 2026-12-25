using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Pc;

/// <param name="RatedSpeed">MT/s that the module reports to the BIOS. Often the base speed, not the XMP or EXPO one.</param>
/// <param name="Speed">MT/s that the memory runs at.</param>
public sealed record MemoryModule(
    string Slot, double SizeGb, string Type, string Manufacturer, string PartNumber, int? RatedSpeed, int? Speed, double? Voltage);

/// <summary>A PCI Express device. The link is the slowest one between the device and the CPU or chipset.</summary>
/// <param name="Generation">Current generation. Graphics cards lower it at idle to save power.</param>
/// <param name="MaxGeneration">What the device itself supports.</param>
public sealed record PcieDevice(string Kind, string Name, int Generation, int Lanes, int MaxGeneration, int MaxLanes);

/// <param name="MaxRefreshRate">The highest rate Windows offers at the current resolution.</param>
public sealed record Display(string Name, int Width, int Height, double RefreshRate, int MaxRefreshRate);

/// <summary>What Windows knows about the hardware. Serial numbers are left out on purpose.</summary>
public sealed record PcInfo(
    IReadOnlyList<MemoryModule> Memory, IReadOnlyList<PcieDevice> Pcie, IReadOnlyList<Display> Displays)
{
    [SupportedOSPlatform("windows")]
    public static PcInfo Read() => new(SmbiosMemory.Read(), PcieReader.Read(), DisplayReader.Read());
}
