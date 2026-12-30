using System.Runtime.Versioning;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Cli;

/// <param name="Words">Fixed words, such as "bios", "diff".</param>
/// <param name="Values">How many values can follow the words.</param>
/// <param name="Options">Options that the command knows, with its mode.</param>
/// <param name="Mode">Flag that selects this command among those with the same words.</param>
internal sealed record Command(
    string[] Words, int[] Values, string[] Options, string Usage, string Help, Func<Arguments, Task<int>> Run, string? Mode = null)
{
    public Command(
        string[] words, int[] values, string[] options, string usage, string help, Func<Arguments, int> run, string? mode = null)
        : this(words, values, options, usage, help, arguments => Task.FromResult(run(arguments)), mode)
    {
    }

    public bool Accepts(Arguments arguments) =>
        arguments.Words.Take(Words.Length).SequenceEqual(Words) && Values.Contains(arguments.Words.Length - Words.Length)
        && (Mode is null || arguments.Has(Mode));
}

/// <summary>Every command with its options, help and action. A new command is a new entry here.</summary>
internal static class Commands
{
    private const int DefaultSeconds = 3, SnapshotSeconds = 10;
    private const string All = "--all", AllowUnknownVersion = "--allow-unknown-version", Html = "--html", Link = "--link",
        Output = "--output", Seconds = "--seconds";

    private static readonly Command[][] Groups =
    [
        [
            new(["init"], [0], [AllowUnknownVersion],
                "init", "Get the BIOS image and the sensor driver without taking a snapshot",
                arguments => OperatingSystem.IsWindows() ? Init(arguments.Has(AllowUnknownVersion)) : NeedsWindows()),
            new(["snapshot"], [0, 1], [Output, "--pipe", Seconds, AllowUnknownVersion],
                "snapshot [<image>]", "Save BIOS settings, sensors and hardware",
                arguments => OperatingSystem.IsWindows() ? TakeSnapshot(arguments) : NeedsWindows()),
            new(["diff"], [0, 2], [All],
                "diff [<before> <after>] [--all]", "Show what changed between two files, or the last two snapshots",
                Diff),
        ],
        [
            new(["mcp"], [0], ["--folder", AllowUnknownVersion],
                "mcp [--folder <folder>]", "Let an AI client take, read and compare snapshots",
                arguments => OperatingSystem.IsWindows()
                    ? McpCommand.Run(arguments["--folder"], arguments.Has(AllowUnknownVersion))
                    : Task.FromResult(NeedsWindows())),
        ],
        [
            new(["power-limits"], [0], [],
                "power-limits", "Print programmed Intel RAPL package limits",
                _ => OperatingSystem.IsWindows() ? SensorCommands.PrintPowerLimits() : NeedsWindows()),
            new(["sensors"], [0], [Output, Seconds],
                "sensors", "Print temperatures, voltages, power, clocks and fans",
                arguments => OperatingSystem.IsWindows()
                    ? SensorCommands.Read(arguments.Seconds(DefaultSeconds), arguments[Output])
                    : NeedsWindows()),
            new(["pc"], [0], [],
                "pc", "Print memory, PCI Express links and displays",
                _ => OperatingSystem.IsWindows() ? PcCommands.Print() : NeedsWindows()),
            new(["bios", "diff"], [2], [],
                "bios diff <before> <after>", "Compare defaults and menus in two BIOS images",
                arguments => BiosCommands.Diff(arguments.Words[2], arguments.Words[3], Console.Out, Console.Error)),
            new(["bios", "identify"], [1], [],
                "bios identify <image>", "Print the board, version and checksum of a BIOS image",
                arguments => BiosCommands.Identify(arguments.Words[2], Console.Out)),
            new(["bios", "check"], [0], [All],
                "bios check [--all]", "Check whether Windows can read the BIOS settings",
                arguments => OperatingSystem.IsWindows() ? BiosCommands.Check(arguments.Has(All), Console.Out) : NeedsWindows()),
            new(["bios", "read"], [0, 1], ["--find", Output, AllowUnknownVersion],
                "bios read [<image>] [--find <text>]", "Print BIOS settings, all or by name and menu",
                arguments => OperatingSystem.IsWindows() ? ReadBios(arguments) : NeedsWindows()),
            new(["report"], [0, 1], [Output, AllowUnknownVersion],
                "report [<image>]", "Prepare a board report: settings to compare and a filled-in form link",
                arguments => OperatingSystem.IsWindows() ? ReportBoard(arguments) : NeedsWindows()),
            new(["report"], [0, 1], [Link],
                "report --link [<snapshot>]", "Make a link that shows a short report on rigpolice.com",
                arguments => ReportLink.Print(FindSnapshot(arguments)), Link),
            new(["report"], [0, 1], [Html, Output],
                "report --html [<snapshot>]", "Make a web page from a snapshot, to share on a forum",
                arguments => HtmlReport.Save(FindSnapshot(arguments), arguments[Output] ?? InHome("report.html")), Html),
        ],
    ];

    /// <exception cref="ArgumentException">The command or one of its options is unknown.</exception>
    public static Command Find(Arguments arguments)
    {
        var command = Groups.SelectMany(group => group).Where(command => command.Accepts(arguments))
            .OrderBy(command => command.Mode is not null).LastOrDefault() ?? throw new ArgumentException("Unknown command.");
        arguments.Allow(command.Options);
        return command;
    }

    public static string Usage => $"""
        rigprobe - RigPolice Probe

        Usage:
        {string.Join("\n\n", Groups.Select(group =>
            string.Join('\n', group.Select(command => $"  rigprobe {command.Usage,-35} {command.Help}"))))}

        Options:
          --output <file>            Save as JSON (snapshot, sensors, bios read), text (report) or a web page (report --html).
                                     snapshot does not replace an existing file
          --seconds <1-3600>         How long to measure sensors (sensors, snapshot)
          --allow-unknown-version    Accept an image that does not state its version, as on ASRock boards
          --version                  Print the version of rigprobe

        Without <image>, snapshot, bios read and report use the one in %USERPROFILE%\rigprobe\bios. Without --output,
        snapshot saves to %USERPROFILE%\rigprobe\snapshots, where diff finds the last two, and report saves
        to %USERPROFILE%\rigprobe\report.txt, with report-form.html next to it. Without <snapshot>, report --link and
        report --html use the last one, and report --html saves to %USERPROFILE%\rigprobe\report.html.
        For snapshot, bios read and report, <image> must match the installed BIOS exactly.
        For bios diff, use two unpacked BIOS files from the board vendor.
        It is only read, never flashed.
        """.ReplaceLineEndings();

    private static int NeedsWindows()
    {
        Console.Error.WriteLine("rigprobe only supports Windows for now.");
        return ExitCode.Failure;
    }

    private static string InHome(string file) => Path.Combine(Directory.CreateDirectory(ProbeHome.Root).FullName, file);

    private static string FindSnapshot(Arguments arguments) =>
        arguments.Words.ElementAtOrDefault(1) ?? SnapshotFolder.OpenDefault().FindLast();

    private static int Diff(Arguments arguments)
    {
        if (arguments.Words is not [_, var before, var after])
        {
            (before, after) = SnapshotFolder.OpenDefault().FindLastTwo();
            Console.WriteLine($"Before: {before}");
            Console.WriteLine($"After:  {after}");
            Console.WriteLine();
        }

        return SnapshotCommands.Diff(
            before, after, arguments.Has(All), Console.Out, Console.Error, Console.IsOutputRedirected);
    }

    [SupportedOSPlatform("windows")]
    private static int Init(bool allowUnknownVersion)
    {
        var installed = BoardInfo.Read();
        Console.WriteLine($"Board: {installed.Vendor} {installed.Model}");
        Console.WriteLine($"BIOS:  {installed.BiosVersion} ({installed.BiosDate})");
        var hasImage = BiosSetup.Create(allowUnknownVersion, Console.Out).Ensure(installed) is not null;
        DriverSetup.Create(Console.Out).Offer();
        if (!hasImage)
            return ExitCode.Failure;

        Console.WriteLine($"Next: run rigprobe snapshot{(allowUnknownVersion ? $" {AllowUnknownVersion}" : "")} as administrator, before and after a change, then rigprobe diff.");
        return ExitCode.Success;
    }

    [SupportedOSPlatform("windows")]
    private static int TakeSnapshot(Arguments arguments)
    {
        var image = arguments.Words.ElementAtOrDefault(1);
        var seconds = arguments.Seconds(SnapshotSeconds);
        var allowUnknownVersion = arguments.Has(AllowUnknownVersion);
        if (arguments["--pipe"] is { } pipe)
            return SnapshotCommands.Send(pipe, image, seconds, allowUnknownVersion);

        var output = arguments[Output] ?? SnapshotFolder.OpenDefault().GetNewFile($"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}");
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
    }

    [SupportedOSPlatform("windows")]
    private static int ReadBios(Arguments arguments)
    {
        var allowUnknownVersion = arguments.Has(AllowUnknownVersion);
        return (arguments.Words.ElementAtOrDefault(2) ?? SnapshotCommands.FindImage(allowUnknownVersion)) is { } image
            ? BiosCommands.Read(image, arguments["--find"], arguments[Output], allowUnknownVersion)
            : ExitCode.Failure;
    }

    [SupportedOSPlatform("windows")]
    private static int ReportBoard(Arguments arguments)
    {
        var allowUnknownVersion = arguments.Has(AllowUnknownVersion);
        return (arguments.Words.ElementAtOrDefault(1) ?? SnapshotCommands.FindImage(allowUnknownVersion)) is { } image
            ? BoardReport.Save(image, arguments[Output] ?? InHome("report.txt"), allowUnknownVersion)
            : ExitCode.Failure;
    }
}
