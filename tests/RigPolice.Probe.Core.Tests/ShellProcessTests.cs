using System.ComponentModel;
using System.Runtime.Versioning;
using RigPolice.Probe.Cli;

namespace RigPolice.Probe.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class ShellProcessTests : IDisposable
{
    private readonly string _path = Directory.CreateTempSubdirectory("rigprobe tests ").FullName;

    public void Dispose() => Directory.Delete(_path, recursive: true);

    [Fact]
    public async Task Program_marked_as_downloaded_starts_without_a_question()
    {
        var program = Path.Combine(_path, "downloaded.exe");
        var output = Path.Combine(_path, "output file.txt");
        File.WriteAllBytes(program, [.. File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "fsutil.exe")), 0]);
        File.WriteAllText(program + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");

        await ShellProcess.Run(program, ["file", "createnew", output, "5"], "open").WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(5, new FileInfo(output).Length);
    }

    [Fact]
    public async Task Program_that_cannot_start_is_reported()
    {
        const int fileNotFound = 2;

        var exception = await Assert.ThrowsAsync<Win32Exception>(() =>
            ShellProcess.Run(Path.Combine(_path, "missing.exe"), [], "open").WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Equal(fileNotFound, exception.NativeErrorCode);
    }
}
