using System.Buffers.Binary;
using System.Text;

namespace RigPolice.Probe.Core.Firmware.Image;

internal sealed class StandardDefaults
{
    private const int RecordHeader = 10;
    private const int GuidSize = 16;
    private const byte AsciiName = 0x02, Valid = 0x80, FormatFlags = 0xFE;

    private readonly Dictionary<string, ReadOnlyMemory<byte>?> _variables = [];

    public static StandardDefaults Read(IEnumerable<FirmwareFile> files)
    {
        var defaults = new StandardDefaults();
        foreach (var section in files.SelectMany(file => file.Sections))
        {
            if (TryReadRecord(section, out _, out var name, out _, out var store) && name == "StdDefaults")
                defaults.AddStore(store);
        }

        return defaults;
    }

    public decimal? Find(BiosSetting setting) =>
        _variables.GetValueOrDefault(Key(setting.Location.Variable, setting.Location.VendorGuid)) is { } data
        && setting.Location.Read(data.Span) is { } value
        && (setting.Kind != BiosSettingKind.Choice || setting.Options.Any(option => option.Value == value))
            ? value
            : null;

    private static string Key(string name, Guid guid) => $"{guid:N}{name}";

    private void AddStore(ReadOnlyMemory<byte> store)
    {
        for (var rest = store; TryReadRecord(rest, out var size, out var name, out var guidIndex, out var data); rest = rest[size..])
        {
            var guidStart = store.Length - GuidSize * (guidIndex + 1);
            if (name is null || guidStart < 0)
                continue;

            var key = Key(name, new Guid(store.Span.Slice(guidStart, GuidSize)));
            if (!_variables.TryAdd(key, data) && _variables[key] is { } known && !known.Span.SequenceEqual(data.Span))
                _variables[key] = null;
        }
    }

    private static bool TryReadRecord(
        ReadOnlyMemory<byte> data, out int size, out string? name, out int guidIndex, out ReadOnlyMemory<byte> value)
    {
        (size, name, guidIndex, value) = (0, null, 0, default);
        var span = data.Span;
        if (span.Length < RecordHeader || !span.StartsWith("NVAR"u8))
            return false;

        size = BinaryPrimitives.ReadUInt16LittleEndian(span[4..]);
        if (size < RecordHeader || size > span.Length)
            return false;

        if ((span[9] & FormatFlags) != (Valid | AsciiName) || size == RecordHeader)
            return true;

        guidIndex = span[RecordHeader];
        var text = span[(RecordHeader + 1)..size];
        var end = text.IndexOf((byte)0);
        if (end < 0)
            return true;

        name = Encoding.ASCII.GetString(text[..end]);
        value = data[(RecordHeader + 1 + end + 1)..size];
        return true;
    }
}
