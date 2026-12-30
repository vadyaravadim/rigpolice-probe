using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public sealed class CommandLineTests : IDisposable
{
    private static readonly BoardInfo Board = new("MSI", "MAG B760M MORTAR II (MS-7E13)", "1.C0", "08/25/2026");
    private readonly string _path = Directory.CreateTempSubdirectory("rigprobe-tests-").FullName;

    public void Dispose() => Directory.Delete(_path, true);

    [Fact]
    public async Task Version_is_printed_for_version()
    {
        var (exitCode, output, error) = await RigProbeProcess.Run("--version");

        Assert.Equal(ExitCode.Success, exitCode);
        Assert.Equal(ProbeVersion.WithoutCommit + Environment.NewLine, output);
        Assert.Empty(error);
    }

    [Theory]
    [InlineData()]
    [InlineData("-h")]
    [InlineData("--help")]
    public async Task Usage_is_printed_without_a_command(params string[] arguments)
    {
        var (exitCode, output, error) = await RigProbeProcess.Run(arguments);

        Assert.Equal(ExitCode.Success, exitCode);
        Assert.Equal(Commands.Usage + Environment.NewLine, output);
        Assert.Empty(error);
    }

    [Fact]
    public async Task Unknown_command_names_the_help()
    {
        var (exitCode, output, error) = await RigProbeProcess.Run("snap");

        Assert.Equal(ExitCode.Failure, exitCode);
        Assert.Empty(output);
        Assert.Equal("Unknown command. Run rigprobe --help to see the commands." + Environment.NewLine, error);
    }

    [Fact]
    public async Task Option_of_another_command_is_refused()
    {
        var (exitCode, output, error) = await RigProbeProcess.Run("pc", "--all");

        Assert.Equal(ExitCode.Failure, exitCode);
        Assert.Empty(output);
        Assert.Equal("Unknown option for this command: --all Run rigprobe --help to see the commands." + Environment.NewLine, error);
    }

    private static SnapshotSetting Ratio(decimal value) =>
        new("CPU Ratio", ["Setup"], BiosSettingKind.Number, value, null, "", "CpuSetup", 12);

    [Fact]
    public async Task Two_files_are_compared_in_the_given_order()
    {
        var before = Path.Combine(_path, "before.json");
        var after = Path.Combine(_path, "after.json");
        (Snapshot.Create(Board) with { Settings = [Ratio(40)] }).Save(before);
        (Snapshot.Create(Board) with { Settings = [Ratio(42)] }).Save(after);

        var (exitCode, output, error) = await RigProbeProcess.Run("diff", before, after);

        Assert.Equal(ExitCode.Success, exitCode);
        Assert.Equal(
            $"""
            BIOS settings
              Setup > CPU Ratio: 40 -> 42

            Sensors
              Not compared: a file has no sensors.
            """.ReplaceLineEndings() + Environment.NewLine,
            output);
        Assert.Empty(error);
    }
}
