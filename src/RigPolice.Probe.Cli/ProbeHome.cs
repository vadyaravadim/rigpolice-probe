using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RigPolice.Probe.Cli;

internal static partial class ProbeHome
{
    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");

    private const uint DoNotVerify = 0x4000;

    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "rigprobe");

    public static string Bios => Path.Combine(Root, "bios");

    public static string Snapshots => Path.Combine(Root, "snapshots");

    [SupportedOSPlatform("windows")]
    public static string FindDownloads()
    {
        Marshal.ThrowExceptionForHR(GetKnownFolderPath(DownloadsFolder, DoNotVerify, 0, out var path));
        return path;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHGetKnownFolderPath", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetKnownFolderPath(in Guid folder, uint flags, nint token, out string path);
}
