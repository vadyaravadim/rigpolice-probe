namespace RigPolice.Probe.Core.Firmware;

/// <param name="Label">Option text, or null when the menu has no text for the value.</param>
public sealed record BiosSettingValue(BiosSetting Setting, decimal Value, string? Label)
{
    /// <summary>Reads current values. Settings whose variable is missing or has another size are left out.</summary>
    public static IReadOnlyList<BiosSettingValue> Read(
        IEnumerable<BiosSetting> settings, IEnumerable<UefiVariable> variables)
    {
        var data = variables.ToDictionary(v => (v.Name, v.VendorGuid), v => v.Data);
        var values = new List<BiosSettingValue>();

        foreach (var setting in settings)
        {
            if (!data.TryGetValue((setting.Location.Variable, setting.Location.VendorGuid), out var variable)
                || setting.Location.Read(variable.Span) is not { } value)
                continue;

            values.Add(new BiosSettingValue(setting, value, setting.LabelFor(value)));
        }

        return values;
    }
}
