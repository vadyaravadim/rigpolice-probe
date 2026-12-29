using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Snapshots;

public sealed record MenuPair(BiosSetting Before, BiosSetting After);

public sealed record MenuAliases(bool IsBefore, IReadOnlyList<BiosSetting> Entries);

public sealed record FirmwareMenuDiff(
    IReadOnlyList<BiosSetting> Added, IReadOnlyList<BiosSetting> Removed, IReadOnlyList<MenuPair> Renamed,
    IReadOnlyList<MenuPair> ChangedOptions, IReadOnlyList<MenuPair> ChangedHelp, IReadOnlyList<MenuAliases> Aliases)
{
    internal static FirmwareMenuDiff Compare(IReadOnlyList<BiosSetting> before, IReadOnlyList<BiosSetting> after,
        IReadOnlyList<BiosSetting> removed, IReadOnlyList<BiosSetting> added,
        IReadOnlyList<BiosSetting> uncertainBefore, IReadOnlyList<BiosSetting> uncertainAfter, IReadOnlyList<MenuPair> matched)
    {
        var anchors = matched.Where(p => VersionComparison.Confidence(p.Before, p.After) == MatchConfidence.High)
            .Select(p => (p.Before.Location, p.After.Location)).ToHashSet();
        var candidates = (from first in removed.Concat(uncertainBefore)
                          join second in added.Concat(uncertainAfter) on MenuKey(first) equals MenuKey(second)
                          where first.Path.Count > 0 && first.Path.SequenceEqual(second.Path, StringComparer.OrdinalIgnoreCase)
                          where anchors.Contains((first.Location, second.Location)) ||
                              !string.IsNullOrWhiteSpace(first.Help) && first.Help == second.Help
                          select new MenuPair(first, second)).ToList();
        var byOld = candidates.ToLookup(p => p.Before);
        var byNew = candidates.ToLookup(p => p.After);
        var renamed = candidates.Where(p => byOld[p.Before].Count() == 1 && byNew[p.After].Count() == 1)
            .Where(p => removed.Contains(p.Before) && added.Contains(p.After)).ToList();

        var pairs = matched.Concat(renamed).ToList();
        var oldGroups = AliasGroups(before);
        var newGroups = AliasGroups(after);
        return new FirmwareMenuDiff(
            [.. added.Except(renamed.Select(p => p.After))],
            [.. removed.Except(renamed.Select(p => p.Before))],
            renamed,
            [.. pairs.Where(p => !p.Before.Options.ToHashSet().SetEquals(p.After.Options))],
            [.. pairs.Where(p => p.Before.Help != p.After.Help)],
            [.. oldGroups.ExceptBy(newGroups.Select(Key), Key).Select(g => new MenuAliases(true, g)),
             .. newGroups.ExceptBy(oldGroups.Select(Key), Key).Select(g => new MenuAliases(false, g))]);
    }

    private static List<List<BiosSetting>> AliasGroups(IEnumerable<BiosSetting> settings) =>
        [.. settings.GroupBy(s => s.Location)
            .Select(g => g.DistinctBy(MenuName).OrderBy(MenuName, StringComparer.Ordinal).ToList())
            .Where(g => g.Count > 1)];

    private static (BiosSettingKind, string, string) MenuKey(BiosSetting setting) =>
        (setting.Kind, setting.Location.Variable.ToUpperInvariant(), string.Join('\0', setting.Path).ToUpperInvariant());

    private static string MenuName(BiosSetting setting) => string.Join('\0', setting.Path.Append(setting.Name));

    private static string Key(List<BiosSetting> group) => string.Join("\0\0", group.Select(MenuName));
}
