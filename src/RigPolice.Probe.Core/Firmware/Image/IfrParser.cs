using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace RigPolice.Probe.Core.Firmware.Image;

internal static class IfrOpcode
{
    public const byte Form = 0x01, Subtitle = 0x02, OneOf = 0x05, CheckBox = 0x06, Numeric = 0x07,
        OneOfOption = 0x09, FormSet = 0x0E, Reference = 0x0F, VarStore = 0x24, VarStoreEfi = 0x26,
        End = 0x29, Default = 0x5B;
}

/// <summary>
/// Turns a menu's opcode stream into settings (UEFI specification, "Forms Encoding").
/// Reads choices, numbers and toggles. Passwords, texts, dates and ordered lists are left out.
/// Visibility conditions are ignored, so settings that the BIOS menu hides are included.
/// </summary>
internal sealed partial class IfrParser(HiiForm form)
{
    private const int MaxDepth = 256;
    private const int QuestionHeader = 11;
    private const int Standard = 0, Manufacturing = 1;
    private const byte OptionDefault = 0x10, OptionManufacturing = 0x20;
    private const byte CheckboxDefault = 0x01, CheckboxManufacturing = 0x02;

    private readonly Dictionary<int, VariableStore> _stores = [];
    private readonly Dictionary<int, string> _formTitles = [];
    private readonly Dictionary<int, int> _parentForms = [];
    private readonly List<Question> _questions = [];

    private sealed record VariableStore(string Name, Guid Guid, int Size);

    private sealed class Question
    {
        public required byte Opcode { get; init; }
        public required int FormId { get; init; }
        public required string[] Subtitles { get; init; }
        public required string Name { get; init; }
        public required string Help { get; init; }
        public required int StoreId { get; init; }
        public required int Offset { get; init; }
        public required int Size { get; init; }
        public required bool IsSigned { get; init; }
        public List<BiosOption> Options { get; } = [];
        public DefaultSource StandardDefault { get; } = new();
        public DefaultSource ManufacturingDefault { get; } = new();
    }

    private sealed class DefaultSource
    {
        private bool? _explicit;
        public decimal? Value { get; private set; }

        public void Set(decimal? value, bool isExplicit = false)
        {
            if (_explicit == true && !isExplicit)
                return;
            Value = _explicit == isExplicit && Value != value ? null : value;
            _explicit = isExplicit;
        }
    }

    private readonly record struct Scope(byte Opcode, string? Subtitle, bool IsQuestion);

    /// <summary>A real stream ends exactly on its last byte with every scope closed.</summary>
    public static bool IsWellFormed(ReadOnlySpan<byte> opcodes)
    {
        // A form set header holds a GUID, title, help and flags, and opens the outer scope.
        if (opcodes.Length < 0x17 || opcodes[0] != IfrOpcode.FormSet || opcodes[1] < (0x80 | 0x17))
            return false;

        var depth = 0;
        while (opcodes.Length >= 2)
        {
            var length = opcodes[1] & 0x7F;
            if (length < 2 || length > opcodes.Length)
                return false;

            var opensScope = (opcodes[1] & 0x80) != 0;
            var closesScope = opcodes[0] == IfrOpcode.End;
            if (opensScope && closesScope)
                return false;

            depth += opensScope ? 1 : closesScope ? -1 : 0;
            if (depth is < 0 or > MaxDepth)
                return false;

            opcodes = opcodes[length..];
            if (depth == 0)
                break;
        }

        return depth == 0 && opcodes.IsEmpty;
    }

    public static HashSet<int> ReadTextIds(ReadOnlySpan<byte> opcodes)
    {
        var ids = new HashSet<int>();
        for (var rest = opcodes; rest.Length >= 2;)
        {
            var body = rest[2..(rest[1] & 0x7F)];
            ReadOnlySpan<int> offsets = rest[0] switch
            {
                IfrOpcode.FormSet => [16, 18],
                IfrOpcode.Form => [2],
                IfrOpcode.OneOfOption => [0],
                IfrOpcode.Subtitle or IfrOpcode.OneOf or IfrOpcode.CheckBox or IfrOpcode.Numeric or IfrOpcode.Reference => [0, 2],
                _ => [],
            };
            foreach (var offset in offsets)
            {
                if (body.Length >= offset + 2 && UInt16(body[offset..]) is > 0 and var id)
                    ids.Add(id);
            }

            rest = rest[(rest[1] & 0x7F)..];
        }

        return ids;
    }

    public IEnumerable<BiosSetting> Parse()
    {
        ReadOpcodes();

        var formSetTitle = Text(form.Opcodes.Span[18..]);
        foreach (var question in _questions)
        {
            // Skip internal questions without a name and those not kept in a UEFI variable.
            if (question.Name.Length == 0 || !_stores.TryGetValue(question.StoreId, out var store) || store.Name.Length == 0)
                continue;

            string[] path = [formSetTitle, .. FormPath(question.FormId), .. question.Subtitles];
            yield return new BiosSetting(
                question.Name,
                question.Help,
                [.. path.Where(part => part.Length > 0).Distinct()],
                question.Opcode switch
                {
                    IfrOpcode.OneOf => BiosSettingKind.Choice,
                    IfrOpcode.CheckBox => BiosSettingKind.Toggle,
                    _ => BiosSettingKind.Number,
                },
                new BiosSettingLocation(store.Name, store.Guid, store.Size, question.Offset, question.Size, question.IsSigned),
                question.Options)
            {
                DefaultValue = question.StandardDefault.Value,
                ManufacturingDefaultValue = question.ManufacturingDefault.Value,
            };
        }
    }

    private void ReadOpcodes()
    {
        var scopes = new Stack<Scope>();
        var formId = 0;
        Question? current = null;

        for (var rest = form.Opcodes.Span; rest.Length >= 2;)
        {
            var opcode = rest[0];
            var length = rest[1] & 0x7F;
            var opensScope = (rest[1] & 0x80) != 0;
            var body = rest[2..length];
            rest = rest[length..];

            string? subtitle = null;
            var isQuestion = false;

            switch (opcode)
            {
                case IfrOpcode.End:
                    if (scopes.Pop().IsQuestion)
                        current = null;
                    continue;

                case IfrOpcode.VarStore when body.Length >= 20:
                    _stores[UInt16(body[16..])] =
                        new VariableStore(Ascii(body[20..]), new Guid(body[..16]), UInt16(body[18..]));
                    break;

                case IfrOpcode.VarStoreEfi when body.Length >= 24:
                    _stores[UInt16(body)] =
                        new VariableStore(Ascii(body[24..]), new Guid(body.Slice(2, 16)), UInt16(body[22..]));
                    break;

                case IfrOpcode.Form when body.Length >= 4:
                    formId = UInt16(body);
                    _formTitles[formId] = Text(body[2..]);
                    break;

                case IfrOpcode.Reference when body.Length >= QuestionHeader + 2:
                    var target = UInt16(body[QuestionHeader..]);
                    if (target != 0 && target != formId)
                        _parentForms.TryAdd(target, formId);
                    break;

                case IfrOpcode.Subtitle when body.Length >= 2:
                    subtitle = Text(body);
                    break;

                case IfrOpcode.OneOf or IfrOpcode.Numeric or IfrOpcode.CheckBox when body.Length > QuestionHeader:
                    current = ReadQuestion(opcode, body, formId, scopes);
                    _questions.Add(current);
                    if (opcode == IfrOpcode.CheckBox)
                    {
                        current.StandardDefault.Set((body[QuestionHeader] & CheckboxDefault) != 0 ? 1 : 0);
                        current.ManufacturingDefault.Set((body[QuestionHeader] & CheckboxManufacturing) != 0 ? 1 : 0);
                    }
                    isQuestion = true;
                    if (!opensScope)
                        current = null;
                    break;

                case IfrOpcode.OneOfOption when current is not null && body.Length >= 4:
                    var option = ReadTypedValue(body[3], body[4..], current.IsSigned);
                    if (option is { } optionValue)
                        current.Options.Add(new BiosOption(Text(body), optionValue));
                    if (current.Opcode == IfrOpcode.OneOf)
                    {
                        if ((body[2] & OptionDefault) != 0)
                            current.StandardDefault.Set(option);
                        if ((body[2] & OptionManufacturing) != 0)
                            current.ManufacturingDefault.Set(option);
                    }
                    break;

                case IfrOpcode.Default when current is not null && body.Length >= 2:
                    var source = UInt16(body) switch
                    {
                        Standard => current.StandardDefault,
                        Manufacturing => current.ManufacturingDefault,
                        _ => null,
                    };
                    source?.Set(!opensScope && body.Length >= 3
                        ? ReadTypedValue(body[2], body[3..], current.IsSigned)
                        : null, isExplicit: true);
                    break;
            }

            if (opensScope)
                scopes.Push(new Scope(opcode, subtitle, isQuestion));
        }
    }

    private Question ReadQuestion(byte opcode, ReadOnlySpan<byte> body, int formId, Stack<Scope> scopes)
    {
        // Except for checkboxes, flags hold the width and how to display the number.
        var flags = body[QuestionHeader];
        var isCheckBox = opcode == IfrOpcode.CheckBox;

        return new Question
        {
            Opcode = opcode,
            FormId = formId,
            Subtitles = [.. scopes.Reverse().Select(s => s.Subtitle).OfType<string>()],
            Name = Text(body),
            Help = Text(body[2..]),
            StoreId = UInt16(body[6..]),
            Offset = UInt16(body[8..]),
            Size = isCheckBox ? 1 : 1 << (flags & 0x03),
            IsSigned = !isCheckBox && (flags & 0x30) == 0,
        };
    }

    private static decimal? ReadTypedValue(byte type, ReadOnlySpan<byte> data, bool isSigned)
    {
        int? size = type switch
        {
            <= 3 => 1 << type, // 8, 16, 32 or 64 bits.
            4 => 1, // Boolean.
            _ => null,
        };

        return size <= data.Length ? BiosSettingLocation.ReadNumber(data[..size.Value], isSigned) : null;
    }

    private List<string> FormPath(int formId)
    {
        var path = new List<string>();
        var visited = new HashSet<int>();
        for (int? id = formId; id is { } known && visited.Add(known);)
        {
            path.Insert(0, _formTitles.GetValueOrDefault(known, ""));
            id = _parentForms.TryGetValue(known, out var parent) ? parent : null;
        }

        return path;
    }

    private string Text(ReadOnlySpan<byte> id) =>
        TerminalCodes().Replace(form.Texts.GetValueOrDefault(UInt16(id), ""), "").Trim();

    [GeneratedRegex(@"\e\{p[^#\e]*#.*|\e\{[^#\e]*#|\e\[[0-9;]*m|[\p{Cc}-[\t\r\n]]", RegexOptions.Singleline)]
    private static partial Regex TerminalCodes();

    private static int UInt16(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);

    private static string Ascii(ReadOnlySpan<byte> data)
    {
        var end = data.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end >= 0 ? data[..end] : data);
    }
}
