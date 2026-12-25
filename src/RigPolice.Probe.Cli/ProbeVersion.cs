using System.Reflection;

namespace RigPolice.Probe.Cli;

internal static class ProbeVersion
{
    public static string Full { get; } =
        typeof(ProbeVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    public static string WithoutCommit => Full.Split('+')[0];
}
