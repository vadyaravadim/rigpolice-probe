using System.Runtime.Versioning;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

[SupportedOSPlatform("windows")]
internal static class BiosCommands
{
    public static int Check(bool listAll)
    {
        var board = BoardInfo.Read();
        Console.WriteLine($"Board:      {board.Vendor} {board.Model}");
        Console.WriteLine($"BIOS:       {board.BiosVersion} ({board.BiosDate})");

        if (!WindowsFirmware.IsUefiBoot())
        {
            Console.Error.WriteLine("Windows is booted in legacy mode, so UEFI variables are unavailable.");
            return ExitCode.SettingsHidden;
        }

        var variables = WindowsFirmware.ReadVariables();
        Console.WriteLine($"Variables:  {variables.Count}");

        PrintVariables("Likely BIOS settings", variables.Where(SetupVariables.IsCandidate));
        if (listAll)
            PrintVariables("All variables", variables);

        var readable = variables.Any(SetupVariables.IsMain);
        Console.WriteLine();
        Console.WriteLine(readable
            ? "Result: the Setup variable is readable."
            : "Result: the Setup variable is NOT visible to Windows.");
        return readable ? ExitCode.Success : ExitCode.SettingsHidden;
    }

    public static int Read(string imagePath, string? find, string? output, bool allowUnknownVersion)
    {
        var values = ReadValues(imagePath, allowUnknownVersion);

        if (output is not null)
        {
            SnapshotCommands.Save(Snapshot.Create(BoardInfo.Read(), values), output);
            return ExitCode.Success;
        }

        foreach (var value in values.Where(v => find is null || Contains(v.Setting, find)))
            Console.WriteLine(Format(value));

        return ExitCode.Success;
    }

    /// <exception cref="InvalidDataException">The image is not of the installed BIOS version.</exception>
    public static IReadOnlyList<BiosSettingValue> ReadValues(string imagePath, bool allowUnknownVersion)
    {
        var board = BoardInfo.Read();
        var image = FirmwareImage.Parse(File.ReadAllBytes(imagePath));

        switch (image.Compare(board.BiosVersion ?? "", board.BiosDate ?? ""))
        {
            case ImageMatch.None:
                throw new InvalidDataException(
                    $"This image is not BIOS {board.BiosVersion} ({board.BiosDate}), which is installed. "
                    + "Values would be wrong, so nothing was read.");

            case ImageMatch.DateOnly when !allowUnknownVersion:
                throw new InvalidDataException(
                    $"The build date matches, but version {board.BiosVersion} is not found in the image. If you are sure that it is "
                    + "the installed version for this board, add --allow-unknown-version.");
        }

        var settings = image.ReadSettings();
        var values = BiosSettingValue.Read(settings, WindowsFirmware.ReadVariables());

        foreach (var warning in image.Warnings)
            Console.Error.WriteLine($"Warning: {warning}");
        if (!VerifiedBoards.Contains(board.Model))
            Console.Error.WriteLine(
                "Warning: values are not verified on this board, so they may be wrong. Compare them with the BIOS menu.");
        Console.Error.WriteLine(
            $"Read {values.Count} of {settings.Count} settings. The rest are not stored in a readable variable.");

        return values;
    }

    private static bool Contains(BiosSetting setting, string text) =>
        setting.Path.Append(setting.Name).Any(part => part.Contains(text, StringComparison.OrdinalIgnoreCase));

    private static string Format(BiosSettingValue value)
    {
        var name = string.Join(" > ", value.Setting.Path.Append(value.Setting.Name));
        var text = value.Label is null ? $"{value.Value}" : $"{value.Label} ({value.Value})";
        return $"{name} = {text}";
    }

    private static void PrintVariables(string title, IEnumerable<UefiVariable> variables)
    {
        Console.WriteLine();
        Console.WriteLine($"{title}:");
        foreach (var variable in variables.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  {variable.Name,-32} {variable.Data.Length,7} B  {variable.VendorGuid}  {variable.Attributes}");
    }
}
