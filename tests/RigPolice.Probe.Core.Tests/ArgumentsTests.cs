using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using RigPolice.Probe.Cli;

namespace RigPolice.Probe.Core.Tests;

public sealed partial class ArgumentsTests
{
    [Fact]
    public void Every_command_in_the_readme_is_accepted()
    {
        var commands = FindCommands(File.ReadAllText(Path.Combine(Root(), "README.md")));

        Assert.Superset(
            new HashSet<string> { "bios read E7E13IMS.1C0 --find loadline", "init", "mcp", "report --link", "snapshot" },
            commands);
        Assert.All(commands.Except(["-h", "--help", "--version"]), command => Parse(command).Seconds(1));
    }

    [Theory]
    [InlineData("snapshots", "Unknown command.")]
    [InlineData("bios read one.rom two.rom", "Unknown command.")]
    [InlineData("diff before.json", "Unknown command.")]
    [InlineData("snapshot --all", "Unknown option for this command: --all")]
    [InlineData("report --html --link", "Unknown option for this command: --link")]
    [InlineData("report --link --output report.html", "Unknown option for this command: --output")]
    public void Unknown_commands_and_options_are_refused(string command, string message) =>
        Assert.Equal(message, Assert.Throws<ArgumentException>(() => Parse(command)).Message);

    [Fact]
    public void Bios_read_needs_no_image() =>
        Assert.Equal("loadline", Parse("bios read --find loadline")["--find"]);

    [Theory]
    [InlineData("--help", true)]
    [InlineData("-h", true)]
    [InlineData("snapshot --help", true)]
    [InlineData("bios read image.rom --find help", false)]
    public void Help_works_after_any_command(string command, bool expected) =>
        Assert.Equal(expected, Arguments.AskForHelp(command.Split(' ')));

    private static Arguments Parse(string command)
    {
        var arguments = new Arguments(command.Split(' '));
        Commands.Find(arguments);
        return arguments;
    }

    private static HashSet<string> FindCommands(string markdown)
    {
        var fences = Fence().Matches(markdown).SelectMany(fence => fence.Groups["code"].Value.Split('\n'));
        var spans = CodeSpan().Matches(Fence().Replace(markdown, "")).Select(span => span.Groups["code"].Value.ReplaceLineEndings(" "));
        return [.. fences.Concat(spans).Select(code => Command().Match(code.Trim()))
            .Where(match => match.Success).Select(match => match.Groups["arguments"].Value)];
    }

    [GeneratedRegex(@"^[ \t]*(?<fence>`{3,}|~{3,})[^\n]*\n(?<code>.*?)^[ \t]*\k<fence>[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fence();

    [GeneratedRegex("`(?<code>[^`]+)`")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"(?:^|^> | -- )(?:rigprobe|\.\\rigprobe\.exe|npx -y rigpolice-probe@(?:latest|beta)) (?<arguments>.+)$")]
    private static partial Regex Command();

    private static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
}
