using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Firmware.Image;

namespace RigPolice.Probe.Core.Snapshots;

public sealed record FirmwareSettingChange(string Name, IReadOnlyList<string> Path, MatchConfidence Confidence,
    DefaultChange? Default, DefaultChange? ManufacturingDefault);

public sealed record FirmwareImageDiff(BoardInfo Before, BoardInfo After,
    int StandardCompared, int ManufacturingCompared, int Uncertain, int Unmatched,
    IReadOnlyList<FirmwareSettingChange> Changes)
{
    public FirmwareMenuDiff Menu { get; init; } = new([], [], [], [], [], []);

    public void RequireComparableDefaults()
    {
        if (StandardCompared == 0 && ManufacturingCompared == 0)
            throw new InvalidDataException("No comparable defaults in these images.");
    }

    public static FirmwareImageDiff Compare(FirmwareImage before, FirmwareImage after)
    {
        var old = before.ReadBoard();
        var current = after.ReadBoard();
        if (old.Vendor != current.Vendor || old.Model != current.Model)
            throw new InvalidDataException($"Different boards: {old.Vendor} {old.Model} and {current.Vendor} {current.Model}.");

        return CompareSettings(old, current, before.ReadSettings(), after.ReadSettings());
    }

    internal static FirmwareImageDiff CompareSettings(BoardInfo old, BoardInfo current,
        IReadOnlyList<BiosSetting> before, IReadOnlyList<BiosSetting> after)
    {
        if (before.Count == 0 || after.Count == 0)
            throw new InvalidDataException("A BIOS image has no readable settings.");

        var changes = new List<FirmwareSettingChange>();
        var matched = new List<MenuPair>();
        var removed = new List<BiosSetting>();
        var added = new List<BiosSetting>();
        var standard = new HashSet<(BiosSettingLocation, BiosSettingLocation)>();
        var manufacturing = new HashSet<(BiosSettingLocation, BiosSettingLocation)>();
        var uncertainBefore = new List<BiosSetting>();
        var uncertainAfter = new List<BiosSetting>();
        foreach (var (left, right, match) in VersionComparison.GroupByName(before, after))
        {
            if (left.Count == 0 || right.Count == 0)
            {
                removed.AddRange(left);
                added.AddRange(right);
                continue;
            }

            if (left is not [var first] || right is not [var second] ||
                match is not { } confidence)
            {
                uncertainBefore.AddRange(left);
                uncertainAfter.AddRange(right);
                continue;
            }

            matched.Add(new MenuPair(first, second));
            var normal = CompareProfile(first, second, first.DefaultValue, second.DefaultValue, standard);
            var factory = CompareProfile(first, second, first.ManufacturingDefaultValue, second.ManufacturingDefaultValue, manufacturing);
            if (normal is not null || factory is not null)
                changes.Add(new FirmwareSettingChange(second.Name, second.Path, confidence, normal, factory));
        }

        var menu = FirmwareMenuDiff.Compare(before, after, removed, added, uncertainBefore, uncertainAfter, matched);
        return new FirmwareImageDiff(old, current, standard.Count, manufacturing.Count,
            uncertainBefore.Count + uncertainAfter.Count,
            menu.Added.Count + menu.Removed.Count, changes)
        { Menu = menu };
    }

    private static DefaultChange? CompareProfile(BiosSetting first, BiosSetting second,
        decimal? old, decimal? current, HashSet<(BiosSettingLocation, BiosSettingLocation)> compared)
    {
        var left = FirmwareDefault.From(first, old);
        var right = FirmwareDefault.From(second, current);
        if (left is null || right is null ||
            first.Kind == BiosSettingKind.Choice && (left.Label is null || right.Label is null) ||
            !compared.Add((first.Location, second.Location)))
            return null;

        return DefaultChange.Compare(left, right, first.Kind, sameBios: false);
    }
}
