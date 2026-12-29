using System.Buffers.Binary;

namespace RigPolice.Probe.Core.Firmware;

public enum BiosSettingKind { Choice, Number, Toggle }

public sealed record BiosOption(string Label, decimal Value);

internal interface ISettingDefinition
{
    string Name { get; }
    string Help { get; }
    IReadOnlyList<string> Path { get; }
    BiosSettingKind Kind { get; }
    string Variable { get; }
}

/// <summary>A BIOS menu setting and where its value is stored.</summary>
public sealed record BiosSetting(
    string Name,
    string Help,
    IReadOnlyList<string> Path,
    BiosSettingKind Kind,
    BiosSettingLocation Location,
    IReadOnlyList<BiosOption> Options) : ISettingDefinition
{
    public decimal? DefaultValue { get; init; }
    public decimal? ManufacturingDefaultValue { get; init; }

    string ISettingDefinition.Variable => Location.Variable;

    internal string? LabelFor(decimal value) => Kind == BiosSettingKind.Toggle
        ? value == 0 ? "Disabled" : "Enabled"
        : Options.FirstOrDefault(option => option.Value == value && option.Label.Length > 0)?.Label;
}

public sealed record BiosSettingLocation(
    string Variable, Guid VendorGuid, int VariableSize, int Offset, int Size, bool IsSigned)
{
    /// <summary>
    /// Returns null when the variable size differs from the image, because the offsets may have moved.
    /// </summary>
    public decimal? Read(ReadOnlySpan<byte> variable) =>
        variable.Length == VariableSize && Offset + Size <= variable.Length
            ? ReadNumber(variable.Slice(Offset, Size), IsSigned)
            : null;

    // Decimal holds the whole signed and unsigned 64-bit range.
    internal static decimal ReadNumber(ReadOnlySpan<byte> data, bool isSigned) => (data.Length, isSigned) switch
    {
        (1, false) => data[0],
        (1, true) => (sbyte)data[0],
        (2, false) => BinaryPrimitives.ReadUInt16LittleEndian(data),
        (2, true) => BinaryPrimitives.ReadInt16LittleEndian(data),
        (4, false) => BinaryPrimitives.ReadUInt32LittleEndian(data),
        (4, true) => BinaryPrimitives.ReadInt32LittleEndian(data),
        (8, false) => BinaryPrimitives.ReadUInt64LittleEndian(data),
        (8, true) => BinaryPrimitives.ReadInt64LittleEndian(data),
        _ => throw new ArgumentOutOfRangeException(nameof(data)),
    };
}
