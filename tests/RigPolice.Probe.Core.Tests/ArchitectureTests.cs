using System.Reflection;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void Product_assemblies_do_not_reference_networking()
    {
        var assemblies = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
            .Select(Path.GetFileName)
            .Where(name => name == "rigprobe.dll" || (name!.StartsWith("RigPolice.Probe.") && !name.Contains("Tests")))
            .Select(name => Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, name!)))
            .ToArray();
        Assert.NotEmpty(assemblies);
        foreach (var assembly in assemblies)
        {
            var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();
            Assert.DoesNotContain(references, name =>
                name?.StartsWith("System.Net", StringComparison.Ordinal) == true ||
                name == "System.Management" ||
                name == "System.DirectoryServices");
        }
    }

    [Fact]
    public void Core_does_not_start_processes()
    {
        var references = typeof(Snapshot).Assembly.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();
        Assert.DoesNotContain(references, name => name == "System.Diagnostics.Process");
    }
}
