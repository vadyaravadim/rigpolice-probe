using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class BiosCommands
{
    public static int Diff(string beforePath, string afterPath, TextWriter output, TextWriter errors)
    {
        var before = Load(beforePath);
        var after = Load(afterPath);
        var diff = FirmwareImageDiff.Compare(before, after);
        output.WriteLine($"Board (SMBIOS): {diff.Before.Vendor} {diff.Before.Model}");
        output.WriteLine($"Before: {beforePath} (SMBIOS {diff.Before.BiosVersion}, {diff.Before.BiosDate})");
        output.WriteLine($"After:  {afterPath} (SMBIOS {diff.After.BiosVersion}, {diff.After.BiosDate})");
        output.WriteLine("Static firmware defaults and menus. Matches are heuristic; no installed settings were read.");
        output.WriteLine($"Compared: {diff.StandardCompared} standard, {diff.ManufacturingCompared} manufacturing defaults.");
        output.WriteLine($"Uncertain entries: {diff.Uncertain}. Unmatched entries: {diff.Unmatched}.");
        output.WriteLine($"Changed settings: {diff.Changes.Count}");
        foreach (var change in diff.Changes)
        {
            output.WriteLine($"  [{change.Confidence}] {string.Join(" > ", change.Path.Append(change.Name))}");
            SnapshotCommands.PrintDefaults(output, change.Default, change.ManufacturingDefault);
        }
        PrintMenu(output, diff.Menu);
        diff.RequireComparableDefaults();
        return ExitCode.Success;

        FirmwareImage Load(string path)
        {
            var image = FirmwareImage.Parse(File.ReadAllBytes(path));
            foreach (var warning in image.Warnings)
                errors.WriteLine($"Warning: {path}: {warning}");
            return image;
        }
    }

    internal static void PrintMenu(TextWriter output, FirmwareMenuDiff menu)
    {
        output.WriteLine($"Added settings: {menu.Added.Count}");
        foreach (var setting in menu.Added)
            output.WriteLine($"  + {Name(setting)}");
        output.WriteLine($"Removed settings: {menu.Removed.Count}");
        foreach (var setting in menu.Removed)
            output.WriteLine($"  - {Name(setting)}");
        output.WriteLine($"Probable renames: {menu.Renamed.Count}");
        foreach (var pair in menu.Renamed)
            output.WriteLine($"  {Name(pair.Before)} -> {pair.After.Name}");

        output.WriteLine($"Changed options: {menu.ChangedOptions.Count}");
        foreach (var pair in menu.ChangedOptions)
        {
            output.WriteLine($"  {Name(pair.After)}");
            foreach (var option in pair.Before.Options.Except(pair.After.Options))
                output.WriteLine($"    - {option.Label} ({option.Value})");
            foreach (var option in pair.After.Options.Except(pair.Before.Options))
                output.WriteLine($"    + {option.Label} ({option.Value})");
        }
        output.WriteLine($"Changed help: {menu.ChangedHelp.Count}");
        foreach (var pair in menu.ChangedHelp)
        {
            output.WriteLine($"  {Name(pair.After)}");
            output.WriteLine($"    - {pair.Before.Help}");
            output.WriteLine($"    + {pair.After.Help}");
        }
        output.WriteLine($"Changed alias groups: {menu.Aliases.Count}");
        foreach (var group in menu.Aliases)
        {
            var location = group.Entries[0].Location;
            output.WriteLine($"  {(group.IsBefore ? "Before" : "After")} {location.Variable}+{location.Offset}");
            foreach (var setting in group.Entries)
                output.WriteLine($"    {Name(setting)}");
        }

        static string Name(BiosSetting setting) => string.Join(" > ", setting.Path.Append(setting.Name));
    }

    public static int Identify(string path, TextWriter output)
    {
        var content = File.ReadAllBytes(path);
        var board = FirmwareImage.Parse(content).ReadBoard();
        output.WriteLine($"Vendor:  {board.Vendor}");
        output.WriteLine($"Model:   {board.Model}");
        output.WriteLine($"Version: {board.BiosVersion}");
        output.WriteLine($"Date:    {board.BiosDate}");
        output.WriteLine($"SHA-256: {BiosCatalog.Hash(content)}");
        if (board.Vendor == "ASRock")
            output.WriteLine("ASRock files hold an SMBIOS version, which is not the release number on the ASRock site.");
        return ExitCode.Success;
    }

    [SupportedOSPlatform("windows")]
    public static int Check(bool listAll, TextWriter output)
    {
        var board = BoardInfo.Read();
        output.WriteLine($"Board:      {board.Vendor} {board.Model}");
        output.WriteLine($"BIOS:       {board.BiosVersion} ({board.BiosDate})");

        if (!WindowsFirmware.IsUefiBoot())
        {
            Console.Error.WriteLine("Windows is booted in legacy mode, so UEFI variables are unavailable.");
            return ExitCode.SettingsHidden;
        }

        var variables = WindowsFirmware.ReadVariables();
        output.WriteLine($"Variables:  {variables.Count}");

        PrintVariables(output, "Likely BIOS settings", variables.Where(SetupVariables.IsCandidate));
        if (listAll)
            PrintVariables(output, "All variables", variables);

        var readable = variables.Any(SetupVariables.IsMain);
        output.WriteLine();
        output.WriteLine(readable
            ? "Result: the Setup variable is readable."
            : "Result: the Setup variable is NOT visible to Windows.");
        return readable ? ExitCode.Success : ExitCode.SettingsHidden;
    }

    [SupportedOSPlatform("windows")]
    public static int Read(string imagePath, string? find, string? output, bool allowUnknownVersion)
    {
        var reading = ReadValues(imagePath, allowUnknownVersion);

        if (output is not null)
        {
            SnapshotCommands.Save(Snapshot.Create(BoardInfo.Read(), reading), output);
            return ExitCode.Success;
        }

        foreach (var value in reading.Values.Where(v => find is null || Contains(v.Setting, find)))
            Console.WriteLine(Format(value));

        return ExitCode.Success;
    }

    /// <exception cref="InvalidDataException">The image is not for the installed board and BIOS version.</exception>
    [SupportedOSPlatform("windows")]
    public static Reading<BiosSettingValue> ReadValues(string imagePath, bool allowUnknownVersion) => ReadValues(
        BoardInfo.Read(), File.ReadAllBytes(imagePath), allowUnknownVersion, BiosCatalog.Embedded, WindowsFirmware.ReadVariables);

    internal static Reading<BiosSettingValue> ReadValues(
        BoardInfo board, byte[] content, bool allowUnknownVersion, BiosCatalog catalog,
        Func<IReadOnlyList<UefiVariable>> readVariables)
    {
        var image = FirmwareImage.Parse(content);

        switch (image.Compare(board))
        {
            case ImageMatch.None:
                throw new InvalidDataException(
                    $"This image is not BIOS {board.BiosVersion} ({board.BiosDate}), which is installed. "
                    + "Values would be wrong, so nothing was read.");

            case ImageMatch.OtherBoard:
                throw new InvalidDataException(
                    $"This image is for {image.ReadBoard().Model}, but {board.Vendor} {board.Model} is installed. "
                    + "Values would be wrong, so nothing was read.");

            case ImageMatch.DateOnly or ImageMatch.UnknownBoard when !allowUnknownVersion && !catalog.Confirms(content, board):
                throw new InvalidDataException(
                    $"The build date matches, but the image does not confirm both the board and version {board.BiosVersion}. "
                    + "If you are sure that it is the installed version for this board, add --allow-unknown-version.");
        }

        var settings = image.ReadSettings();
        var values = BiosSettingValue.Read(settings, readVariables());
        List<string> warnings =
            [.. image.Warnings.Select(w => $"Part of the BIOS image was not read, so settings may be missing: {w}")];

        foreach (var warning in warnings)
            Console.Error.WriteLine($"Warning: {warning}");
        if (!VerifiedBoards.Contains(board.Model))
            Console.Error.WriteLine(
                "Warning: values are not verified on this board, so they may be wrong. Compare them with the BIOS menu.");
        Console.Error.WriteLine(
            $"Read {values.Count} of {settings.Count} settings. The rest are not stored in a readable variable.");

        return new(values, warnings);
    }

    private static bool Contains(BiosSetting setting, string text) =>
        setting.Path.Append(setting.Name).Any(part => part.Contains(text, StringComparison.OrdinalIgnoreCase));

    private static string Format(BiosSettingValue value)
    {
        var name = string.Join(" > ", value.Setting.Path.Append(value.Setting.Name));
        var text = value.Label is null ? $"{value.Value}" : $"{value.Label} ({value.Value})";
        var configured = ConfiguredValue.From(value.Setting.Name, value.Setting.Help, value.Setting.Kind, value.Value, value.Label);
        return configured is null ? $"{name} = {text}" : $"{name} = {text} (configured: {configured.Display})";
    }

    private static void PrintVariables(TextWriter output, string title, IEnumerable<UefiVariable> variables)
    {
        output.WriteLine();
        output.WriteLine($"{title}:");
        foreach (var variable in variables.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
            output.WriteLine($"  {variable.Name,-32} {variable.Data.Length,7} B  {variable.VendorGuid}  {variable.Attributes}");
    }
}
