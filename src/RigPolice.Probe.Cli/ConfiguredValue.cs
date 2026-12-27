using System.Globalization;
using System.Text.RegularExpressions;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal sealed partial record ConfiguredValue(string Display, string Source)
{
    public static ConfiguredValue? From(SnapshotSetting setting) =>
        From(setting.Name, setting.Help, setting.Kind, setting.Value, setting.Label);

    public static ConfiguredValue? From(string name, string? help, BiosSettingKind kind, decimal value, string? label)
    {
        if (kind != BiosSettingKind.Number || label is not null || value < long.MinValue || value > ulong.MaxValue ||
            value != decimal.Truncate(value))
            return null;

        help ??= string.Empty;
        if (value == 0)
        {
            var auto = ZeroMeansAuto().Match(help);
            return auto.Success ? new ConfiguredValue("Auto", auto.Value) : null;
        }

        var title = TitleUnit().Match(name);
        var scale = HelpScale().Match(help);
        if (scale.Success && (title.Success || scale.NextMatch().Success))
            return null;

        var source = scale.Success ? scale : title;
        if (!source.Success)
            return null;

        if (source.Groups["max"] is { Success: true } maximum &&
            (value < 0 || !decimal.TryParse(maximum.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var bound) || value > bound))
            return null;

        var display = source.Groups["unit"].Value switch
        {
            "mW" => FormattableString.Invariant($"{value / 1000:0.###} W"),
            "mA" => FormattableString.Invariant($"{value / 1000:0.###} A"),
            "mV" => FormattableString.Invariant($"{value / 1000:0.000} V"),
            "W" or "A" => FormattableString.Invariant($"{value:0} {source.Groups["unit"].Value}"),
            "1/100 mOhms" => FormattableString.Invariant($"{value / 100:0.00} mΩ"),
            "1/4 A" => FormattableString.Invariant($"{value / 4:0.##} A"),
            "1/8 A" => FormattableString.Invariant($"{value / 8:0.###} A"),
            _ => null,
        };
        return display is null ? null : new ConfiguredValue(display, source.Value);
    }

    [GeneratedRegex(@"(?:\A|(?<=\.\s))0 (?:=|means) AUTO(?:/HW default)?(?=\.(?:\s|$)|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ZeroMeansAuto();

    [GeneratedRegex(@"(?:\[(?<unit>mW|mA|mV|W|A)\]|\((?<unit>mW|mA|mV|W|A)\))\z")]
    private static partial Regex TitleUnit();

    [GeneratedRegex(@"\b(?:defined in (?<unit>1/100 mOhms)|represented in (?<unit>1/[48] A) increments|Range is 0 *- *(?<max>[0-9]+)(?<unit>mV))\b")]
    private static partial Regex HelpScale();
}
