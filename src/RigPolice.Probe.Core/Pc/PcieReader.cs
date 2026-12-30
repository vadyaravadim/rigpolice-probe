using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Pc;

internal readonly record struct PcieLink(int Generation, int Lanes)
{
    /// <summary>
    /// The slowest link on the way to a device. A graphics card can contain a switch of its own: the card then
    /// reports the fast link inside it, while the slot is one step up.
    /// </summary>
    public static PcieLink Slowest(IReadOnlyCollection<PcieLink> path) =>
        path.MinBy(link => link.Lanes * Math.Pow(2, link.Generation));
}

[SupportedOSPlatform("windows")]
internal static class PcieReader
{
    private const uint Success = 0;

    private static readonly Guid Pci = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62");
    private static readonly Guid Device = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly Guid Driver = new("a8b865dd-2e3d-4094-ad97-e593a70c75d6");

    private static readonly PcNativeMethods.PropertyKey
        BaseClass = new(Pci, 3), Generation = new(Pci, 9), Lanes = new(Pci, 10), MaxGeneration = new(Pci, 11),
        MaxLanes = new(Pci, 12), Description = new(Device, 2), FriendlyName = new(Device, 14),
        DriverDate = new(Driver, 2), DriverVersion = new(Driver, 3);

    public static IReadOnlyList<PcieDevice> Read()
    {
        var devices = new List<PcieDevice>();

        foreach (var id in ReadDeviceIds())
        {
            if (PcNativeMethods.LocateDevice(out var device, id, 0) != Success)
                continue;

            var kind = ReadNumber(device, BaseClass) switch { 1 => "Storage", 2 => "Network", 3 => "Graphics", _ => null };
            var maxGeneration = ReadNumber(device, MaxGeneration);
            var maxLanes = ReadNumber(device, MaxLanes);
            var path = ReadPath(device);
            if (kind is null || maxGeneration == 0 || maxLanes == 0 || path.Count == 0)
                continue; // Another kind of device, or one built into the CPU or chipset without a link.

            var link = PcieLink.Slowest(path);
            devices.Add(new PcieDevice(
                kind, ReadName(device, kind), link.Generation, link.Lanes, maxGeneration, maxLanes,
                ReadText(device, DriverVersion) is { Length: > 0 } version ? version : null,
                ParseDriverDate(ReadProperty(device, DriverDate))));
        }

        return [.. devices.OrderBy(d => d.Kind, StringComparer.Ordinal).ThenBy(d => d.Name, StringComparer.Ordinal)];
    }

    private static unsafe string[] ReadDeviceIds()
    {
        const uint flags = PcNativeMethods.FilterEnumerator | PcNativeMethods.FilterPresent;
        if (PcNativeMethods.GetDeviceIdListSize(out var length, "PCI", flags) != Success || length == 0)
            return [];

        var buffer = new char[length];
        fixed (char* pointer = buffer)
            return PcNativeMethods.GetDeviceIdList("PCI", pointer, length, flags) == Success
                ? new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                : [];
    }

    private static List<PcieLink> ReadPath(uint device)
    {
        const int maxDepth = 16;
        var path = new List<PcieLink>();

        for (var i = 0; i < maxDepth; i++)
        {
            var link = new PcieLink(ReadNumber(device, Generation), ReadNumber(device, Lanes));
            if (link is { Generation: > 0, Lanes: > 0 })
                path.Add(link);
            if (PcNativeMethods.GetParent(out device, device, 0) != Success)
                break;
        }

        return path;
    }

    private static string ReadName(uint device, string kind)
    {
        // Every NVMe controller has the same name, and the drive below it has the model.
        if (kind == "Storage" && PcNativeMethods.GetChild(out var drive, device, 0) == Success
            && ReadText(drive, FriendlyName) is { Length: > 0 } model)
            return model;

        return ReadText(device, FriendlyName) is { Length: > 0 } name ? name : ReadText(device, Description);
    }

    /// <summary>Windows stores the day of the driver package as midnight UTC.</summary>
    internal static DateOnly? ParseDriverDate(ReadOnlySpan<byte> fileTime)
    {
        if (fileTime.Length != sizeof(long))
            return null;

        var value = BinaryPrimitives.ReadInt64LittleEndian(fileTime);
        return value > 0 && value <= DateTime.MaxValue.ToFileTimeUtc() ? DateOnly.FromDateTime(DateTime.FromFileTimeUtc(value)) : null;
    }

    private static int ReadNumber(uint device, in PcNativeMethods.PropertyKey key) =>
        ReadProperty(device, key) is { Length: 4 } data ? BinaryPrimitives.ReadInt32LittleEndian(data) : 0;

    private static string ReadText(uint device, in PcNativeMethods.PropertyKey key) =>
        new string(MemoryMarshal.Cast<byte, char>(ReadProperty(device, key))).TrimEnd('\0').Trim();

    private static unsafe byte[] ReadProperty(uint device, in PcNativeMethods.PropertyKey key)
    {
        var buffer = new byte[1024];
        var size = (uint)buffer.Length;
        fixed (byte* pointer = buffer)
            return PcNativeMethods.GetProperty(device, key, out _, pointer, ref size, 0) == Success ? buffer[..(int)size] : [];
    }
}
