using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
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

    [Fact]
    public void Core_references_only_known_libraries() => Assert.Equal(
        [
            "LibreHardwareMonitorLib", "Microsoft.Win32.Primitives", "Microsoft.Win32.Registry", "SharpCompress", "System.Collections",
            "System.Linq", "System.Memory", "System.Runtime", "System.Runtime.InteropServices", "System.Runtime.Intrinsics",
            "System.Security.Cryptography", "System.Security.Principal.Windows", "System.Text.Encodings.Web", "System.Text.Json",
            "System.Text.RegularExpressions",
        ],
        typeof(Snapshot).Assembly.GetReferencedAssemblies().Select(reference => reference.Name).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("RigPolice.Probe.Core.dll",
        "advapi32.dll!AdjustTokenPrivileges", "advapi32.dll!LookupPrivilegeValueW", "advapi32.dll!OpenProcessToken",
        "cfgmgr32.dll!CM_Get_Child", "cfgmgr32.dll!CM_Get_DevNode_PropertyW", "cfgmgr32.dll!CM_Get_Device_ID_ListW",
        "cfgmgr32.dll!CM_Get_Device_ID_List_SizeW", "cfgmgr32.dll!CM_Get_Parent", "cfgmgr32.dll!CM_Locate_DevNodeW",
        "kernel32.dll!GetCurrentProcess", "kernel32.dll!GetFirmwareType", "kernel32.dll!GetSystemFirmwareTable",
        "ntdll.dll!NtEnumerateSystemEnvironmentValuesEx", "user32.dll!DisplayConfigGetDeviceInfo", "user32.dll!EnumDisplaySettingsW",
        "user32.dll!GetDisplayConfigBufferSizes", "user32.dll!QueryDisplayConfig")]
    [InlineData("rigprobe.dll", "shell32.dll!SHGetKnownFolderPath", "shell32.dll!ShellExecuteExW")]
    public void Windows_functions_are_only_the_known_ones(string assembly, params string[] functions) =>
        Assert.Equal(functions, Read(assembly, reader =>
            from handle in reader.MethodDefinitions
            let method = reader.GetMethodDefinition(handle)
            where method.Attributes.HasFlag(MethodAttributes.PinvokeImpl)
            let import = method.GetImport()
            select $"{reader.GetString(reader.GetModuleReference(import.Module).Name)}!{reader.GetString(import.Name)}"));

    [Theory]
    [InlineData("RigPolice.Probe.Core.dll", @"^(LibreHardwareMonitor|Microsoft\.Win32)\.",
        "Computer..ctor", "Computer.Close", "Computer.Open", "Computer.get_Hardware", "Computer.set_IsCpuEnabled",
        "Computer.set_IsGpuEnabled", "Computer.set_IsMemoryEnabled", "Computer.set_IsMotherboardEnabled",
        "Computer.set_IsStorageEnabled", "IHardware.Update", "IHardware.get_HardwareType", "IHardware.get_Name", "IHardware.get_Sensors",
        "IHardware.get_SubHardware", "ISensor.get_Identifier", "ISensor.get_Name", "ISensor.get_SensorType", "ISensor.get_Value",
        "IntelMsr..ctor", "IntelMsr.Close", "IntelMsr.ReadMsr", "Registry.LocalMachine",
        "RegistryKey.GetValue", "RegistryKey.OpenSubKey")]
    [InlineData("RigPolice.Probe.Core.dll",
        @"^System\.(Activator|Environment|IO|Reflection|Runtime\.InteropServices\.(Marshal|NativeLibrary)|Type)\b(?!.*Attribute$)",
        "Assembly.GetManifestResourceStream", "Environment.get_CurrentManagedThreadId", "File.ReadAllText", "FileStream..ctor",
        "InvalidDataException..ctor", "Marshal.GetLastPInvokeError", "Marshal.GetLastSystemError", "Marshal.SetLastPInvokeError",
        "Marshal.SetLastSystemError", "MemoryStream..ctor", "Stream.ReadExactly", "Stream.Write", "Type.GetTypeFromHandle",
        "Type.get_Assembly", "Type.op_Equality")]
    [InlineData("rigprobe.dll", @"^(LibreHardwareMonitor|Microsoft\.Win32)\.", "SafeWaitHandle..ctor")]
    public void Only_known_members_reach_sensors_the_registry_files_and_other_code(
        string assembly, string types, params string[] members) =>
        Assert.Equal(members, Read(assembly, reader =>
            from handle in reader.MemberReferences
            let member = reader.GetMemberReference(handle)
            where member.Parent.Kind == HandleKind.TypeReference
            let type = reader.GetTypeReference((TypeReferenceHandle)member.Parent)
            let name = reader.GetString(type.Name)
            where Regex.IsMatch($"{reader.GetString(type.Namespace)}.{name}", types)
            select $"{name}.{reader.GetString(member.Name)}"));

    [Theory]
    [InlineData(@"\bProcess\b", "BiosSetup.cs", "DriverSetup.cs", "ShellProcess.cs")]
    [InlineData(@"\bShellProcess\b", "ElevatedSnapshot.cs", "ShellProcess.cs")]
    [InlineData(@"\bDriverSetup\b", "Commands.cs", "DriverSetup.cs")]
    [InlineData(@"\bSystem\.IO\.Pipes\b", "ElevatedSnapshot.cs")]
    public void Command_line_starts_processes_and_opens_pipes_only_in_known_files(string code, params string[] files) =>
        Assert.Equal(files, FindFiles(code));

    [Theory]
    [InlineData(@"\bHtmlReport\b", "Commands.cs", "HtmlReport.cs")]
    [InlineData(@"\bReportLink\b", "Commands.cs", "ReportLink.cs")]
    [InlineData(@"\bMcp\b|\bModelContextProtocol\b", "Commands.cs", "Mcp")]
    [InlineData(@"\b(Bios|Pc|Sensor|Snapshot)Commands\b",
        "BiosCommands.cs", "BoardReport.cs", "Commands.cs", "PcCommands.cs", "SensorCommands.cs", "SnapshotCommands.cs")]
    public void Interfaces_do_not_depend_on_each_other(string code, params string[] files) =>
        Assert.Equal(files, FindFiles(code).Select(file => file.Split(Path.DirectorySeparatorChar)[0]).Distinct());

    private static IEnumerable<string> FindFiles(string code)
    {
        var folder = Path.Combine(Root(), "src", "RigPolice.Probe.Cli");

        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => Regex.IsMatch(File.ReadAllText(file), code))
            .Select(file => Path.GetRelativePath(folder, file))
            .Where(file => !file.StartsWith("obj", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
    }

    private static string[] Read(string assembly, Func<MetadataReader, IEnumerable<string>> select)
    {
        using var image = new PEReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory, assembly)));
        return [.. select(image.GetMetadataReader()).Distinct().Order(StringComparer.Ordinal)];
    }

    private static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
}
