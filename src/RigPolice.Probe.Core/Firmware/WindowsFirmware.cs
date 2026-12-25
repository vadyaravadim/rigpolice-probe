using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Core.Firmware;

/// <summary>Read-only access to UEFI variables. Nothing here can write to firmware.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsFirmware
{
    private const uint MaxBufferSize = 16 * 1024 * 1024;

    public static bool IsUefiBoot()
    {
        if (!NativeMethods.GetFirmwareType(out var type))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        return type == NativeMethods.FirmwareType.Uefi;
    }

    /// <exception cref="UnauthorizedAccessException">The process is not elevated.</exception>
    public static unsafe IReadOnlyList<UefiVariable> ReadVariables()
    {
        EnableFirmwarePrivilege();

        uint size = 0;
        var status = NativeMethods.NtEnumerateSystemEnvironmentValuesEx(
            NativeMethods.VariableNamesAndValues, null, ref size);

        // The list can grow between calls, so retry with the size that Windows reports.
        while (status == NativeMethods.StatusBufferTooSmall && size is > 0 and <= MaxBufferSize)
        {
            var buffer = new byte[size];
            fixed (byte* pointer = buffer)
            {
                status = NativeMethods.NtEnumerateSystemEnvironmentValuesEx(
                    NativeMethods.VariableNamesAndValues, pointer, ref size);
            }

            if (status == 0)
                return UefiVariableListParser.Parse(buffer.AsSpan(0, (int)Math.Min(size, (uint)buffer.Length)));
        }

        if (status == 0)
            return [];

        throw new InvalidOperationException($"Windows refused to list UEFI variables (NTSTATUS 0x{status:X8}).");
    }

    private static void EnableFirmwarePrivilege()
    {
        if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TokenAdjustPrivileges | NativeMethods.TokenQuery,
                out var token))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        using (token)
        {
            if (!NativeMethods.LookupPrivilegeValue(null, "SeSystemEnvironmentPrivilege", out var luid))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            var privilege = new NativeMethods.SingleTokenPrivilege
            {
                Count = 1,
                Luid = luid,
                Attributes = NativeMethods.PrivilegeEnabled,
            };

            var adjusted = NativeMethods.AdjustTokenPrivileges(token, false, in privilege, 0, 0, 0);
            var error = Marshal.GetLastPInvokeError();

            // The call succeeds even when the privilege was not granted.
            if (error == NativeMethods.ErrorNotAllAssigned)
                throw new UnauthorizedAccessException("Reading UEFI variables requires administrator rights.");
            if (!adjusted)
                throw new Win32Exception(error);
        }
    }
}
