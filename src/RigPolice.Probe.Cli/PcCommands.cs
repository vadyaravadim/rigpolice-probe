using System.Runtime.Versioning;
using RigPolice.Probe.Core.Pc;

namespace RigPolice.Probe.Cli;

[SupportedOSPlatform("windows")]
internal static class PcCommands
{
    public static int Print()
    {
        var pc = PcInfo.Read();

        Console.WriteLine("Memory");
        foreach (var m in pc.Memory)
            Console.WriteLine($"  {m.Slot,-20} {m.SizeGb:0.#} GB {m.Type} {m.Manufacturer} {m.PartNumber}, "
                + $"runs at {m.Speed?.ToString() ?? "?"} MT/s{(m.Voltage is null ? "" : $", {m.Voltage:0.###} V")}");

        Console.WriteLine();
        Console.WriteLine("PCI Express");
        foreach (var d in pc.Pcie)
            Console.WriteLine($"  {d.Kind,-10} {d.Name}: Gen{d.Generation} x{d.Lanes}, supports Gen{d.MaxGeneration} x{d.MaxLanes}"
                + (d.DriverVersion is { } version ? $", driver {version}{(d.DriverDate is { } date ? FormattableString.Invariant($" ({date:yyyy-MM-dd})") : "")}" : ""));
        Console.WriteLine("  Graphics cards lower the generation at idle. Check it under load.");

        Console.WriteLine();
        Console.WriteLine("Displays");
        foreach (var d in pc.Displays)
            Console.WriteLine($"  {d.Name}: {d.Width}x{d.Height}, {d.RefreshRate:0.##} Hz, up to {d.MaxRefreshRate} Hz at this resolution");

        return ExitCode.Success;
    }
}
