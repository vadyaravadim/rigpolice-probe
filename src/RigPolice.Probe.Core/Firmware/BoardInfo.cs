using System.Runtime.Versioning;
using Microsoft.Win32;

namespace RigPolice.Probe.Core.Firmware;

public sealed record BoardInfo(string? Vendor, string? Model, string? BiosVersion, string? BiosDate)
{
    [SupportedOSPlatform("windows")]
    public static BoardInfo Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");

        return new BoardInfo(
            key?.GetValue("BaseBoardManufacturer") as string,
            key?.GetValue("BaseBoardProduct") as string,
            key?.GetValue("BIOSVersion") as string,
            key?.GetValue("BIOSReleaseDate") as string);
    }
}
