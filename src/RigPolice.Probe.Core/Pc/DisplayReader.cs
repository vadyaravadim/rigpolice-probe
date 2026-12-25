using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Pc;

/// <summary>Reads active displays. Offsets follow the DISPLAYCONFIG and DEVMODEW structures from wingdi.h.</summary>
[SupportedOSPlatform("windows")]
internal static class DisplayReader
{
    private const int PathSize = 72, ModeSize = 64;
    private const int PathTarget = 20, PathRefreshRate = 48; // Inside a path. The source starts at 0.
    private const uint SourceName = 1, TargetName = 2;

    public static unsafe IReadOnlyList<Display> Read()
    {
        if (PcNativeMethods.GetDisplayConfigBufferSizes(
                PcNativeMethods.OnlyActivePaths, out var pathCount, out var modeCount) != 0 || pathCount == 0)
            return [];

        var paths = new byte[pathCount * PathSize];
        var modes = new byte[Math.Max(modeCount, 1) * ModeSize];
        fixed (byte* pathPointer = paths, modePointer = modes)
        {
            if (PcNativeMethods.QueryDisplayConfig(
                    PcNativeMethods.OnlyActivePaths, ref pathCount, pathPointer, ref modeCount, modePointer, 0) != 0)
                return [];
        }

        var displays = new List<Display>();
        for (var i = 0; i < pathCount; i++)
        {
            var path = paths.AsSpan(i * PathSize, PathSize);
            var adapter = ReadDeviceInfo(SourceName, path, size: 84, textOffset: 20);
            var monitor = ReadDeviceInfo(TargetName, path[PathTarget..], size: 420, textOffset: 36, textLength: 128);
            if (ReadMode(adapter, uint.MaxValue) is not { } current) // The current mode.
                continue;

            var numerator = BinaryPrimitives.ReadUInt32LittleEndian(path[PathRefreshRate..]);
            var denominator = BinaryPrimitives.ReadUInt32LittleEndian(path[(PathRefreshRate + 4)..]);
            displays.Add(new Display(
                monitor.Length > 0 ? monitor : "Built-in display",
                current.Width, current.Height,
                denominator > 0 ? Math.Round((double)numerator / denominator, 2) : current.RefreshRate,
                ReadMaxRefreshRate(adapter, current)));
        }

        return displays;
    }

    private static int ReadMaxRefreshRate(string adapter, (int Width, int Height, int RefreshRate) current)
    {
        var max = current.RefreshRate;
        for (uint i = 0; ReadMode(adapter, i) is { } mode; i++)
            if (mode.Width == current.Width && mode.Height == current.Height)
                max = Math.Max(max, mode.RefreshRate);

        return max;
    }

    /// <summary>Asks for a name. The start of a path's source and target holds the adapter (8 bytes) and the id (4).</summary>
    private static unsafe string ReadDeviceInfo(
        uint type, ReadOnlySpan<byte> endpoint, int size, int textOffset, int? textLength = null)
    {
        var request = new byte[size];
        BinaryPrimitives.WriteUInt32LittleEndian(request, type);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), size);
        endpoint[..12].CopyTo(request.AsSpan(8));

        fixed (byte* pointer = request)
            if (PcNativeMethods.DisplayConfigGetDeviceInfo(pointer) != 0)
                return "";

        var text = MemoryMarshal.Cast<byte, char>(request.AsSpan(textOffset, textLength ?? size - textOffset));
        var end = text.IndexOf('\0');
        return new string(end >= 0 ? text[..end] : text).Trim();
    }

    private static unsafe (int Width, int Height, int RefreshRate)? ReadMode(string adapter, uint index)
    {
        const ushort modeSize = 220;
        var mode = new byte[modeSize];
        BinaryPrimitives.WriteUInt16LittleEndian(mode.AsSpan(68), modeSize);

        fixed (byte* pointer = mode)
            if (PcNativeMethods.EnumDisplaySettings(adapter, index, pointer) == 0)
                return null;

        return (
            BinaryPrimitives.ReadInt32LittleEndian(mode.AsSpan(172)),
            BinaryPrimitives.ReadInt32LittleEndian(mode.AsSpan(176)),
            BinaryPrimitives.ReadInt32LittleEndian(mode.AsSpan(184)));
    }
}
