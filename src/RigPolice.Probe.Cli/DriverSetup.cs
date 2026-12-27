using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using RigPolice.Probe.Core.Sensors;

namespace RigPolice.Probe.Cli;

internal sealed class DriverSetup(bool isInstalled, Func<int> install, TextReader input, TextWriter output)
{
    [SupportedOSPlatform("windows")]
    public static DriverSetup Create(TextWriter output) => new(SensorReader.IsDriverInstalled, RunWinget, Console.In, output);

    public void Offer()
    {
        if (isInstalled)
            return;

        output.WriteLine();
        output.WriteLine("CPU and motherboard sensors need the PawnIO driver, which is not installed. BIOS settings do not need it.");
        output.WriteLine("winget can download and install it. Some anti-cheats have blocked older versions of this driver.");
        if (!Question.Ask("Install PawnIO?", input, output))
            return;

        try
        {
            if (install() != 0)
                output.WriteLine("winget did not finish, see its message above. You can also get PawnIO from https://pawnio.eu.");
        }
        catch (Win32Exception exception)
        {
            output.WriteLine($"winget did not start: {exception.Message} You can also get PawnIO from https://pawnio.eu.");
        }
    }

    private static int RunWinget()
    {
        var winget = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        using var process = Process.Start(new ProcessStartInfo(winget, "install --id namazso.PawnIO --exact --source winget"))
            ?? throw new InvalidOperationException("Windows did not start winget.");
        process.WaitForExit();
        return process.ExitCode;
    }
}
