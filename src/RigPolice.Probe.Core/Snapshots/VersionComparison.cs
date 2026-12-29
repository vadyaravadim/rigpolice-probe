using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Core.Snapshots;

public enum MatchConfidence { High, Medium }

public sealed record UnresolvedSetting(SnapshotSetting Setting, bool IsBefore);

public sealed record VersionComparison(
    int High, int Medium, IReadOnlyList<SettingChange> Changes,
    IReadOnlyList<UnresolvedSetting> Uncertain, IReadOnlyList<UnresolvedSetting> Unmatched)
{
    internal static bool HaveSameBoard(BoardInfo before, BoardInfo after) =>
        !string.IsNullOrWhiteSpace(before.Vendor) && before.Vendor == after.Vendor &&
        !string.IsNullOrWhiteSpace(before.Model) && before.Model == after.Model;

    internal static bool CanCompare(BoardInfo before, BoardInfo after) =>
        HaveSameBoard(before, after) &&
        !string.IsNullOrWhiteSpace(before.BiosVersion) && !string.IsNullOrWhiteSpace(after.BiosVersion) &&
        before.BiosVersion != after.BiosVersion;

    internal static VersionComparison Compare(
        IReadOnlyList<SnapshotSetting> before, IReadOnlyList<SnapshotSetting> after)
    {
        var changes = new List<SettingChange>();
        var uncertain = new List<UnresolvedSetting>();
        var unmatched = new List<UnresolvedSetting>();
        int high = 0, medium = 0;

        foreach (var (left, right, match) in GroupByName(before.DistinctBy(Location), after.DistinctBy(Location)))
        {
            if (left is [var first] && right is [var second] && match is { } confidence &&
                (first.Label is null) == (second.Label is null) &&
                (first.Kind != BiosSettingKind.Choice ||
                    !string.IsNullOrWhiteSpace(first.Label) && !string.IsNullOrWhiteSpace(second.Label)))
            {
                if (confidence == MatchConfidence.High)
                    high++;
                else
                    medium++;

                var change = new SettingChange(first, second) { Confidence = confidence };
                if (change.HasChanges)
                    changes.Add(change);
            }
            else
            {
                var target = left.Count == 0 || right.Count == 0 ? unmatched : uncertain;
                target.AddRange(left.Select(s => new UnresolvedSetting(s, true)));
                target.AddRange(right.Select(s => new UnresolvedSetting(s, false)));
            }
        }

        return new VersionComparison(high, medium, changes, uncertain, unmatched);

        static (string, int) Location(SnapshotSetting setting) => (setting.Variable, setting.Offset);
    }

    internal static IEnumerable<(List<T> Before, List<T> After, MatchConfidence? Confidence)> GroupByName<T>(
        IEnumerable<T> before, IEnumerable<T> after) where T : ISettingDefinition
    {
        var old = before.ToLookup(s => s.Name, StringComparer.OrdinalIgnoreCase);
        var current = after.ToLookup(s => s.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var name in old.Select(g => g.Key).Union(current.Select(g => g.Key), StringComparer.OrdinalIgnoreCase))
        {
            var left = old[name].ToList();
            var right = current[name].ToList();
            if (left is [var singleOld] && right is [var singleNew])
            {
                yield return (left, right, Confidence(singleOld, singleNew));
                continue;
            }

            foreach (var key in new Func<T, string>[] { PathKey, VariableAndPathKey })
            {
                var oldKeys = left.ToLookup(key, StringComparer.OrdinalIgnoreCase);
                var newKeys = right.ToLookup(key, StringComparer.OrdinalIgnoreCase);
                foreach (var group in oldKeys)
                {
                    if (group.Key.Length == 0 || group.Count() != 1 || newKeys[group.Key].Count() != 1)
                        continue;

                    var first = group.Single();
                    var second = newKeys[group.Key].Single();
                    left.Remove(first);
                    right.Remove(second);
                    yield return ([first], [second], Confidence(first, second));
                }
            }

            if (left.Count + right.Count > 0)
                yield return (left, right, null);
        }

        static string PathKey(T setting) => string.Join('\0', setting.Path);
        static string VariableAndPathKey(T setting) => PathKey(setting) is { Length: > 0 } path ? $"{setting.Variable}\0{path}" : "";
    }

    internal static MatchConfidence? Confidence(ISettingDefinition first, ISettingDefinition second)
    {
        if (string.IsNullOrWhiteSpace(first.Name) || first.Kind != second.Kind)
            return null;

        if (first.Path.Count > 0 && first.Path.SequenceEqual(second.Path, StringComparer.OrdinalIgnoreCase))
            return MatchConfidence.High;

        return !string.IsNullOrWhiteSpace(first.Help) && first.Help == second.Help ? MatchConfidence.Medium : null;
    }
}
