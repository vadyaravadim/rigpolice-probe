using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace RigPolice.Probe.Core.Firmware;

[SupportedOSPlatform("windows")]
internal static partial class NativeMethods
{
    internal const uint TokenAdjustPrivileges = 0x20;
    internal const uint TokenQuery = 0x08;
    internal const uint PrivilegeEnabled = 0x02;
    internal const int ErrorNotAllAssigned = 1300;
    internal const uint StatusBufferTooSmall = 0xC0000023;
    internal const uint VariableNamesAndValues = 2;

    internal enum FirmwareType { Unknown = 0, Bios = 1, Uefi = 2 }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid
    {
        internal uint LowPart;
        internal int HighPart;
    }

    /// <summary>TOKEN_PRIVILEGES with exactly one entry.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SingleTokenPrivilege
    {
        internal uint Count;
        internal Luid Luid;
        internal uint Attributes;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFirmwareType(out FirmwareType type);

    // Returns a pseudo handle that must not be closed.
    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenProcessToken(nint process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AdjustTokenPrivileges(
        SafeAccessTokenHandle token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        in SingleTokenPrivilege newState,
        uint bufferLength,
        nint previousState,
        nint returnLength);

    // Undocumented, but the only user-mode way to list UEFI variables.
    [LibraryImport("ntdll.dll")]
    internal static unsafe partial uint NtEnumerateSystemEnvironmentValuesEx(
        uint informationClass, byte* buffer, ref uint bufferLength);
}
