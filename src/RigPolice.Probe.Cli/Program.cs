using RigPolice.Probe.Cli;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;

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

    if (arguments.Words is ["diff"])
    {
        arguments.Allow("--all");
        var (older, newer) = new SnapshotFolder(Directory.CreateDirectory(ProbeHome.Snapshots).FullName).FindLastTwo();
        Console.WriteLine($"Before: {older}");
        Console.WriteLine($"After:  {newer}");
        Console.WriteLine();
        return SnapshotCommands.Diff(older, newer, arguments.Has("--all"));
    }

    if (arguments.Words is ["report"] or ["report", _] && arguments.Has("--html"))
    {
        arguments.Allow("--html", "--output");
        return HtmlReport.Save(
            arguments.Words.ElementAtOrDefault(1) ?? new SnapshotFolder(Directory.CreateDirectory(ProbeHome.Snapshots).FullName).FindLast(),
            arguments["--output"] ?? Path.Combine(Directory.CreateDirectory(ProbeHome.Root).FullName, "report.html"));
    }

    if (arguments.Words is ["report"] or ["report", _] && arguments.Has("--link"))
    {
        arguments.Allow("--link");
        return ReportLink.Print(
            arguments.Words.ElementAtOrDefault(1) ?? new SnapshotFolder(Directory.CreateDirectory(ProbeHome.Snapshots).FullName).FindLast());
    }

    if (arguments.Words is ["bios", "diff", var oldImage, var newImage])
    {
        arguments.Allow();
        return BiosCommands.Diff(oldImage, newImage, Console.Out, Console.Error);
    }

    if (arguments.Words is ["bios", "identify", var unknownImage])
    {
        arguments.Allow();
        return BiosCommands.Identify(unknownImage, Console.Out);
    }

    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("rigprobe only supports Windows for now.");
        return ExitCode.Failure;
    }

    switch (arguments.Words)
    {
        case ["init"]:
            arguments.Allow("--allow-unknown-version");
            var installed = BoardInfo.Read();
            Console.WriteLine($"Board: {installed.Vendor} {installed.Model}");
            Console.WriteLine($"BIOS:  {installed.BiosVersion} ({installed.BiosDate})");
            var acceptUnknownVersion = arguments.Has("--allow-unknown-version");
            var hasImage = BiosSetup.Create(acceptUnknownVersion, Console.Out).Ensure(installed) is not null;
            DriverSetup.Create(Console.Out).Offer();
            if (!hasImage)
                return ExitCode.Failure;
            Console.WriteLine($"Next: run rigprobe snapshot{(acceptUnknownVersion ? " --allow-unknown-version" : "")} as administrator, before and after a change, then rigprobe diff.");
            return ExitCode.Success;

        case ["snapshot"] or ["snapshot", _]:
            arguments.Allow("--output", "--pipe", "--seconds", "--allow-unknown-version");
            var image = arguments.Words.ElementAtOrDefault(1);
            var seconds = arguments.Seconds(SnapshotSeconds);
            var allowUnknownVersion = arguments.Has("--allow-unknown-version");
            if (arguments["--pipe"] is { } pipe)
                return SnapshotCommands.Send(pipe, image, seconds, allowUnknownVersion);

            var output = arguments["--output"] ?? new SnapshotFolder(Directory.CreateDirectory(ProbeHome.Snapshots).FullName)
                .GetNewFile($"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}");
            if (File.Exists(output))
                throw new InvalidOperationException($"{output} already exists. Choose another name.");

            Measurement.Start().Dispose();
            if (image is null)
            {
                image = SnapshotCommands.FindImage(allowUnknownVersion);
                if (SnapshotCommands.IsInteractive)
                    DriverSetup.Create(Console.Error).Offer();
            }

            SnapshotCommands.TakeAndSave(image, seconds, allowUnknownVersion, output);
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

        case ["report"] or ["report", _]:
            arguments.Allow("--output", "--allow-unknown-version");
            var acceptUnknownImage = arguments.Has("--allow-unknown-version");
            if ((arguments.Words.ElementAtOrDefault(1) ?? SnapshotCommands.FindImage(acceptUnknownImage)) is not { } reportImage)
                return ExitCode.Failure;

            return BoardReport.Save(
                reportImage,
                arguments["--output"] ?? Path.Combine(Directory.CreateDirectory(ProbeHome.Root).FullName, "report.txt"),
                acceptUnknownImage);

        case ["bios", "check"]:
            arguments.Allow("--all");
            return BiosCommands.Check(arguments.Has("--all"), Console.Out);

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
      rigprobe init                                Get the BIOS image and the sensor driver without taking a snapshot
      rigprobe snapshot [<image>]                  Save BIOS settings, sensors and hardware
      rigprobe diff [<before> <after>] [--all]     Show what changed between two files, or the last two snapshots

      rigprobe mcp [--folder <folder>]             Let an AI client take, read and compare snapshots

      rigprobe power-limits                        Print programmed Intel RAPL package limits
      rigprobe sensors                             Print temperatures, voltages, power, clocks and fans
      rigprobe pc                                  Print memory, PCI Express links and displays
      rigprobe bios diff <before> <after>          Compare defaults and menus in two BIOS images
      rigprobe bios identify <image>               Print the board, version and checksum of a BIOS image
      rigprobe bios check [--all]                  Check whether Windows can read the BIOS settings
      rigprobe bios read <image> [--find <text>]   Print BIOS settings, all or by name and menu
      rigprobe report [<image>]                    Prepare a board report: settings to compare and a filled-in form link
      rigprobe report --link [<snapshot>]          Make a link that shows a short report on rigpolice.com
      rigprobe report --html [<snapshot>]          Make a web page from a snapshot, to share on a forum

    Options:
      --output <file>            Save as JSON (snapshot, sensors, bios read), text (report) or a web page (report --html).
                                 snapshot does not replace an existing file
      --seconds <1-3600>         How long to measure sensors (sensors, snapshot)
      --allow-unknown-version    Accept an image that does not state its version, as on ASRock boards
      --version                  Print the version of rigprobe

    Without <image>, snapshot and report use the one in %USERPROFILE%\rigprobe\bios. Without --output,
    snapshot saves to %USERPROFILE%\rigprobe\snapshots, where diff finds the last two, and report saves
    to %USERPROFILE%\rigprobe\report.txt. Without <snapshot>, report --link and
    report --html use the last one, and report --html saves to %USERPROFILE%\rigprobe\report.html.
    For snapshot, bios read and report, <image> must match the installed BIOS exactly.
    For bios diff, use two unpacked BIOS files from the board vendor.
    It is only read, never flashed.
    """);
