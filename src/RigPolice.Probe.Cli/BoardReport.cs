using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using RigPolice.Probe.Core.Firmware;

namespace RigPolice.Probe.Cli;

internal sealed partial record BoardReport(IReadOnlyList<BiosSettingValue> Suggested, string Link, bool LinkHasCheck)
{
    public const int RequiredMatches = 5;
    public const int MaxEscapedLinkLength = 6000;
    private const string FormUrl = "https://github.com/vadyaravadim/rigpolice-probe/issues/new?template=board-report.yml";

    private static readonly Regex[] FamiliarSettings =
    [
        MemoryProfile(), PowerLimit(), LoadLine(), FanControl(), Threads(), CStates(), ResizableBar(), Virtualization(),
        PowerLoss(), FastBoot(),
    ];

    public static BoardReport Create(
        BoardInfo board, string probeVersion, string check, IReadOnlyList<BiosSettingValue> values)
    {
        var suggested = Suggest(values);
        var link = new StringBuilder(FormUrl);
        Add("title", $"Board report: {board.Vendor} {board.Model}");
        Add("board", $"{board.Vendor} {board.Model}, BIOS {board.BiosVersion} ({board.BiosDate})");
        Add("version", probeVersion);
        Add("settings", Table(suggested));

        var withoutCheck = link.ToString();
        Add("check", Spaces().Replace(check.Trim(), " "));
        var linkHasCheck = Uri.EscapeDataString(link.ToString()).Length <= MaxEscapedLinkLength;
        return new BoardReport(suggested, linkHasCheck ? link.ToString() : withoutCheck, linkHasCheck);

        void Add(string field, string value) => link.Append('&').Append(field).Append('=')
            .Append(Uri.EscapeDataString(value).Replace("%20", "+", StringComparison.Ordinal));
    }

    [SupportedOSPlatform("windows")]
    public static int Save(string imagePath, string output, bool allowUnknownVersion)
    {
        var values = BiosCommands.ReadValues(imagePath, allowUnknownVersion);
        using var check = new StringWriter();
        BiosCommands.Check(listAll: false, check);
        var report = Create(BoardInfo.Read(), ProbeVersion.WithoutCommit, check.ToString(), values);
        if (report.Suggested.Count == 0)
            throw new InvalidDataException("No familiar settings were found. Fill in the board report form by hand: " + FormUrl);

        using var text = new StringWriter();
        report.Write(text, check.ToString());
        File.WriteAllText(output, text.ToString());
        Console.Write(text);
        Console.Error.WriteLine($"Saved to {output}");
        return ExitCode.Success;
    }

    public void Write(TextWriter output, string check)
    {
        output.WriteLine($"1. Restart into the BIOS menu and compare {RequiredMatches} settings, for example from this list.");
        output.WriteLine("   At least 2 should differ from the default. Skip what your menu hides. To find others, use rigprobe bios read.");
        output.WriteLine();
        foreach (var value in Suggested)
            output.WriteLine($"   {Name(value)} = {Text(value)}{(IsChanged(value) ? " (not the default)" : "")}");
        output.WriteLine();
        output.WriteLine("2. Open this link, type what the BIOS menu shows, delete the rows you skipped and choose the result:");
        output.WriteLine();
        output.WriteLine(Link);
        output.WriteLine();
        if (!LinkHasCheck)
        {
            output.WriteLine("The link would be too long with the output of bios check, so paste it into the form yourself:");
            output.WriteLine();
            output.WriteLine(check.Trim());
            output.WriteLine();
        }
        output.WriteLine("Probe sent nothing. Opening the link passes its contents to GitHub, and the report you submit is public.");
    }

    private static List<BiosSettingValue> Suggest(IReadOnlyList<BiosSettingValue> values) =>
    [
        .. FamiliarSettings
            .Select(familiar => values
                .Where(value => familiar.IsMatch(Clean(value.Setting.Name)))
                .OrderByDescending(IsChanged)
                .ThenBy(value => value.Setting.Path.Contains("My Favorite"))
                .ThenBy(value => value.Setting.Path.Count)
                .FirstOrDefault())
            .OfType<BiosSettingValue>()
            .OrderByDescending(IsChanged),
    ];

    private static string Table(IReadOnlyList<BiosSettingValue> suggested) => string.Join('\n',
    [
        "| Setting | Probe | BIOS menu | Changed from default? |",
        "|---|---|---|---|",
        .. suggested.Select(value => $"| {Cell(Name(value))} | {Cell(Text(value))} |  | {Changed(value)} |"),
    ]);

    private static string Changed(BiosSettingValue value) =>
        value.Setting.DefaultValue is null ? "Unknown" : IsChanged(value) ? "Yes" : "No";

    private static bool IsChanged(BiosSettingValue value) =>
        value.Setting.DefaultValue is { } defaultValue && defaultValue != value.Value;

    private static string Name(BiosSettingValue value) =>
        string.Join(" > ", value.Setting.Path.Append(value.Setting.Name).Select(Clean));

    private static string Clean(string text) => Spaces().Replace(TerminalCodes().Replace(text, ""), " ").Trim();

    private static string Text(BiosSettingValue value) => value.Label is { } label ? Clean(label) : $"{value.Value}";

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);

    [GeneratedRegex(@"\b(?:XMP|EXPO|DOCP)\b(?! Booster)|^Ai Overclock Tuner$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MemoryProfile();

    [GeneratedRegex(@"^(?:Long Duration (?:Package )?Power Limit|(?:CPU )?Package Power Limit|Power Limit 1|PL1|PPT Limit)\b(?!.*\b(?:Lock|Override|Time)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PowerLimit();

    [GeneratedRegex(@"^(?:CPU|VDDCR_CPU)\b(?!.*\b(?:Input|GT|SA|AUX)\b).*Load-?\s?line Calibration", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoadLine();

    [GeneratedRegex(@"^(?:CPU|SYS|System|PUMP|Chassis)\b.*\bFan\s?\d?\b.*\b(?:Mode|Control|Profile|Temperature)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FanControl();

    [GeneratedRegex(@"^(?:Intel )?Hyper-?\s?Threading|^SMT (?:Control|Mode)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Threads();

    [GeneratedRegex(@"^(?:Intel C-State|CPU C-?\s?States?|C-?\s?States?|Global C-state)(?: Control| Support)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CStates();

    [GeneratedRegex(@"Re-?Siz(?:e|able) BAR|^Above 4G\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ResizableBar();

    [GeneratedRegex(@"^(?:SVM Mode|VT-d|Intel.*Virtualization)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Virtualization();

    [GeneratedRegex(@"\bAC[ /]Power Loss|^AC BACK$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PowerLoss();

    [GeneratedRegex(@"^(?:MSI |Memory )?Fast Boot$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FastBoot();

    [GeneratedRegex(@"\e\{[^#]*#|\e\[[0-9;]*m|(?:Level )?%\d*d(?:\.%\d*d)?")]
    private static partial Regex TerminalCodes();

    [GeneratedRegex(" {2,}")]
    private static partial Regex Spaces();
}
