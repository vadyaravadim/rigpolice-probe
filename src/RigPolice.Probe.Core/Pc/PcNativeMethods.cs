using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Pc;

[SupportedOSPlatform("windows")]
internal static unsafe partial class PcNativeMethods
{
    internal const uint FilterEnumerator = 0x001;
    internal const uint FilterPresent = 0x100;
    internal const uint OnlyActivePaths = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PropertyKey(Guid category, uint id)
    {
        internal readonly Guid Category = category;
        internal readonly uint Id = id;
    }

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetSystemFirmwareTable(uint provider, uint table, byte* buffer, uint size);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetDeviceIdListSize(out uint length, string filter, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint GetDeviceIdList(string filter, char* buffer, uint length, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint LocateDevice(out uint device, string id, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    internal static partial uint GetParent(out uint parent, uint device, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Child")]
    internal static partial uint GetChild(out uint child, uint device, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    internal static partial uint GetProperty(
        uint device, in PropertyKey key, out uint type, byte* buffer, ref uint size, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [LibraryImport("user32.dll")]
    internal static partial int QueryDisplayConfig(
        uint flags, ref uint pathCount, byte* paths, ref uint modeCount, byte* modes, nint topology);

    [LibraryImport("user32.dll")]
    internal static partial int DisplayConfigGetDeviceInfo(byte* request);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int EnumDisplaySettings(string device, uint index, byte* mode);
}
