using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class SnapshotCommands
{
    [SupportedOSPlatform("windows")]
    public static string? FindImage(bool allowUnknownVersion)
    {
        if (!WindowsFirmware.IsUefiBoot())
        {
            Console.Error.WriteLine("No BIOS settings: Windows is booted in legacy mode.");
            return null;
        }

        var board = BoardInfo.Read();
        if (IsInteractive)
            return BiosSetup.Create(allowUnknownVersion, Console.Error).Ensure(board);

        var found = new BiosFolder(ProbeHome.Bios, allowUnknownVersion).Find(board);
        Console.Error.WriteLine(found.Path is null ? found.Note : $"BIOS image: {found.Path}");
        return found.Path;
    }

    public static bool IsInteractive =>
        CanAsk(Console.IsInputRedirected || Console.IsErrorRedirected, Environment.IsPrivilegedProcess);

    internal static bool CanAsk(bool isRedirected, bool isAdministrator) => !isRedirected && isAdministrator;

    [SupportedOSPlatform("windows")]
    public static Snapshot Take(
        string? imagePath, int seconds, bool allowUnknownVersion, TextWriter errors, Action<int>? onSecond = null,
        CancellationToken cancellationToken = default)
    {
        // Settings first: a wrong image should fail before the long measurement.
        var settings = imagePath is null ? null : BiosCommands.ReadValues(imagePath, allowUnknownVersion, errors);
        var sensors = SensorCommands.Measure(seconds, errors, onSecond, cancellationToken);

        return Snapshot.Create(BoardInfo.Read(), settings, seconds, sensors, PcInfo.Read()) with
        {
            IntelRapl = IntelRapl.Read(),
        };
    }

    [SupportedOSPlatform("windows")]
    public static int Send(string pipe, string? imagePath, int seconds, bool allowUnknownVersion) =>
        ElevatedSnapshot.Send(pipe, onSecond => Take(imagePath, seconds, allowUnknownVersion, Console.Error, onSecond));

    public static void Save(Snapshot snapshot, string path, FileMode mode = FileMode.Create)
    {
        snapshot.Save(path, mode);
        Console.Error.WriteLine($"Saved to {path}");
    }

    [SupportedOSPlatform("windows")]
    public static void TakeAndSave(string? imagePath, int seconds, bool allowUnknownVersion, string path) =>
        SaveNew(() => Take(imagePath, seconds, allowUnknownVersion, Console.Error), path);

    internal static void SaveNew(Func<Snapshot> take, string path, string lockName = Measurement.LockName)
    {
        using var measurement = Measurement.Start(lockName);
        Save(take(), path, FileMode.CreateNew);
    }

    public static int Diff(
        string beforePath, string afterPath, bool showAll, TextWriter output, TextWriter errors, bool isRedirected)
    {
        var before = Snapshot.Load(beforePath);
        var after = Snapshot.Load(afterPath);
        var diff = SnapshotDiff.Compare(before, after);

        foreach (var warning in before.Warnings ?? [])
            errors.WriteLine($"Warning: {beforePath}: {warning}");
        foreach (var warning in after.Warnings ?? [])
            errors.WriteLine($"Warning: {afterPath}: {warning}");
        if (diff.Notes.Contains(DiffNote.UncheckedSettings))
            errors.WriteLine(SnapshotDiffPrinter.Describe(DiffNote.UncheckedSettings, before, after));

        var printer = new SnapshotDiffPrinter(before, after, diff, output);
        printer.PrintSettings(beforePath, afterPath);
        printer.PrintPowerLimits();
        printer.PrintHardware();
        printer.PrintSensors(showAll);
        if (diff.Sensors is not null)
            PrintStarRequest(output, isRedirected);
        return ExitCode.Success;
    }

    internal static void PrintStarRequest(TextWriter output, bool isRedirected)
    {
        if (isRedirected)
            return;

        output.WriteLine();
        output.WriteLine("Useful? A star on GitHub helps others find it: https://github.com/vadyaravadim/rigpolice-probe");
    }
}
