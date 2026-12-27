using System.ComponentModel;
using RigPolice.Probe.Cli;

namespace RigPolice.Probe.Core.Tests;

public class DriverSetupTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("\n", 0)]
    [InlineData("n\n", 0)]
    [InlineData("install\n", 0)]
    [InlineData("y\n", 1)]
    [InlineData(" Yes \n", 1)]
    public void Driver_is_installed_only_with_consent(string answer, int expected)
    {
        var (installs, output) = Offer(answer, () => 0);

        Assert.Equal(expected, installs);
        Assert.EndsWith("Install PawnIO? [y/N] ", output);
        Assert.Contains("winget can download and install it. Some anti-cheats have blocked older versions of this driver.", output);
    }

    [Fact]
    public void Installed_driver_is_not_offered() => Assert.Equal((0, ""), Offer("y\n", () => 0, isInstalled: true));

    [Fact]
    public void Failed_installation_leaves_the_manual_way()
    {
        Assert.Contains("see its message above. You can also get PawnIO from https://pawnio.eu", Offer("y\n", () => 1).Output);
        Assert.Contains("winget did not start: No winget. You can also get PawnIO from https://pawnio.eu",
            Offer("y\n", () => throw new Win32Exception("No winget.")).Output);
    }

    private static (int Installs, string Output) Offer(string answer, Func<int> install, bool isInstalled = false)
    {
        var installs = 0;
        var output = new StringWriter();
        new DriverSetup(isInstalled, () => { installs++; return install(); }, new StringReader(answer), output).Offer();
        return (installs, output.ToString());
    }
}
