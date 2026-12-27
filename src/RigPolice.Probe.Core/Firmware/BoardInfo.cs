using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RigPolice.Probe.Core.Firmware;

public sealed partial record BoardInfo(string? Vendor, string? Model, string? BiosVersion, string? BiosDate)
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

    public static string GetModelKey(string model) =>
        MsiBoardCode().Match(model) is { Success: true } code ? code.Value : model;

    [GeneratedRegex(@"\(MS-[0-9A-Z]{4}\)\z")]
    private static partial Regex MsiBoardCode();
}
