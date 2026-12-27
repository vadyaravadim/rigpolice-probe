using RigPolice.Probe.Cli;
using RigPolice.Probe.Cli.Mcp;

const int DefaultSeconds = 3, SnapshotSeconds = 10;

if (args is [] or ["--help"] or ["-h"])
{
    PrintUsage();
    return ExitCode.Success;
}

if (args is ["--version"])
{
    Console.WriteLine(ProbeVersion.WithoutCommit);
    return ExitCode.Success;
}

try
{
    var arguments = new Arguments(args);

    if (arguments.Words is ["diff", var before, var after])
    {
        arguments.Allow("--all");
        return SnapshotCommands.Diff(before, after, arguments.Has("--all"));
    }

    if (arguments.Words is ["bios", "diff", var oldImage, var newImage])
    {
        arguments.Allow();
        return BiosCommands.Diff(oldImage, newImage, Console.Out, Console.Error);
    }

    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("rigprobe only supports Windows for now.");
        return ExitCode.Failure;
    }

    switch (arguments.Words)
    {
        case ["snapshot"] or ["snapshot", _]:
            arguments.Allow("--output", "--pipe", "--seconds", "--allow-unknown-version");
            var image = arguments.Words.ElementAtOrDefault(1);
            var seconds = arguments.Seconds(SnapshotSeconds);
            var allowUnknownVersion = arguments.Has("--allow-unknown-version");
            if (arguments["--pipe"] is { } pipe)
                return SnapshotCommands.Send(pipe, image, seconds, allowUnknownVersion);

            var output = arguments["--output"] ?? throw new ArgumentException("snapshot needs --output <file>.");
            SnapshotCommands.Save(SnapshotCommands.Take(image, seconds, allowUnknownVersion), output);
            return ExitCode.Success;

        case ["mcp"]:
            arguments.Allow("--folder", "--allow-unknown-version");
            return await McpCommand.Run(arguments["--folder"], arguments.Has("--allow-unknown-version"));

        case ["power-limits"]:
            arguments.Allow();
            return SensorCommands.PrintPowerLimits();

        case ["pc"]:
            arguments.Allow();
            return PcCommands.Print();

        case ["sensors"]:
            arguments.Allow("--output", "--seconds");
            return SensorCommands.Read(arguments.Seconds(DefaultSeconds), arguments["--output"]);

        case ["bios", "check"]:
            arguments.Allow("--all");
            return BiosCommands.Check(arguments.Has("--all"));

        case ["bios", "read", var biosImage]:
            arguments.Allow("--find", "--output", "--allow-unknown-version");
            return BiosCommands.Read(
                biosImage, arguments["--find"], arguments["--output"], arguments.Has("--allow-unknown-version"));

        default:
            throw new ArgumentException("Unknown command.");
    }
}
catch (ArgumentException exception)
{
    Console.Error.WriteLine($"{exception.Message} Run rigprobe --help to see the commands.");
    return ExitCode.Failure;
}
catch (UnauthorizedAccessException exception)
{
    Console.Error.WriteLine($"{exception.Message} Run rigprobe from an elevated terminal.");
    return ExitCode.NeedsAdministrator;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Error: {exception.Message}");
    return ExitCode.Failure;
}

static void PrintUsage() => Console.WriteLine("""
    rigprobe - RigPolice Probe

    Usage:
      rigprobe snapshot [<image>] --output <file>  Save sensors and hardware, and BIOS settings if an image is given
      rigprobe diff <before> <after> [--all]       Show what changed between two saved files

      rigprobe mcp [--folder <folder>]             Let an AI client take, read and compare snapshots

      rigprobe power-limits                        Print programmed Intel RAPL package limits
      rigprobe sensors                             Print temperatures, voltages, power, clocks and fans
      rigprobe pc                                  Print memory, PCI Express links and displays
      rigprobe bios diff <before> <after>          Compare defaults and menus in two BIOS images
      rigprobe bios check [--all]                  Check whether Windows can read the BIOS settings
      rigprobe bios read <image> [--find <text>]   Print BIOS settings, all or by name and menu

    Options:
      --output <file>            Save as JSON (sensors, bios read)
      --seconds <1-3600>         How long to measure sensors (sensors, snapshot)
      --allow-unknown-version    Accept an image that does not state its version, as on ASRock boards
      --version                  Print the version of rigprobe

    For snapshot and bios read, <image> must match the installed BIOS exactly.
    For bios diff, use two unpacked BIOS files from the board vendor.
    It is only read, never flashed.
    """);
