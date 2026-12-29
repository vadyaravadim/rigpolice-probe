using System.Globalization;
using RigPolice.Probe.Core.Pc;

namespace RigPolice.Probe.Core.Snapshots;

/// <param name="Before">Null when the part was not there.</param>
/// <param name="After">Null when the part is not there any more.</param>
public sealed record PcChange(string Name, string? Before, string? After);

internal static class PcDiff
{
    public static IReadOnlyList<PcChange> Compare(PcInfo before, PcInfo after)
    {
        var old = Describe(before);
        var current = Describe(after);

        return
        [
            .. old.Keys.Union(current.Keys)
                .Select(name => new PcChange(name, old.GetValueOrDefault(name), current.GetValueOrDefault(name)))
                .Where(change => change.Before != change.After)
        ];
    }

    private static Dictionary<string, string> Describe(PcInfo pc)
    {
        // The current PCIe generation is left out: graphics cards change it all the time to save power.
        var facts = pc.Memory.Select(m => ($"Memory {m.Slot}",
                Text($"{m.SizeGb:0.#} GB {m.Type} {m.PartNumber}, {m.Speed} MT/s, {m.Voltage:0.###} V")))
            .Concat(pc.Pcie.Select(d => ($"PCIe {d.Name}", Text($"x{d.Lanes}{(d.DriverVersion is { } version ? $", driver {version}" + (d.DriverDate is { } date ? $" ({date:yyyy-MM-dd})" : "") : "")}"))))
            .Concat(pc.Displays.Select(d => ($"Display {d.Name}", Text($"{d.Width}x{d.Height}, {d.RefreshRate:0.##} Hz"))));

        // Two equal monitors or drives get a number.
        return facts.GroupBy(f => f.Item1)
            .SelectMany(g => g.Select((f, i) => (Name: i == 0 ? g.Key : $"{g.Key} #{i + 1}", f.Item2)))
            .ToDictionary(f => f.Name, f => f.Item2);
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
