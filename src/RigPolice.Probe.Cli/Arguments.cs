namespace RigPolice.Probe.Cli;

/// <summary>Splits a command line into words and options such as "--seconds 60" or "--all".</summary>
internal sealed class Arguments
{
    private static readonly string[] Flags = ["--all", "--allow-unknown-version", "--html", "--link"];
    private readonly Dictionary<string, string> _options = [];

    public string[] Words { get; }

    public static bool AskForHelp(string[] args) => args is [] or ["-h"] || args.Contains("--help");

    /// <exception cref="ArgumentException">An option is repeated or has no value, or the command or one of its options is unknown.</exception>
    public Arguments(string[] args)
    {
        var words = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                words.Add(args[i]);
                continue;
            }

            var name = args[i];
            var value = "";
            if (!Flags.Contains(name) && (++i == args.Length || (value = args[i]).StartsWith("--", StringComparison.Ordinal)))
                throw new ArgumentException($"{name} needs a value.");
            if (!_options.TryAdd(name, value))
                throw new ArgumentException($"{name} is given twice.");
        }

        Words = [.. words];
        Allow(Words switch
        {
            ["diff"] or ["diff", _, _] => ["--all"],
            ["report"] or ["report", _] when Has("--html") => ["--html", "--output"],
            ["report"] or ["report", _] when Has("--link") => ["--link"],
            ["report"] or ["report", _] => ["--output", "--allow-unknown-version"],
            ["bios", "diff", _, _] or ["bios", "identify", _] or ["power-limits"] or ["pc"] => [],
            ["bios", "check"] => ["--all"],
            ["bios", "read"] or ["bios", "read", _] => ["--find", "--output", "--allow-unknown-version"],
            ["init"] => ["--allow-unknown-version"],
            ["snapshot"] or ["snapshot", _] => ["--output", "--pipe", "--seconds", "--allow-unknown-version"],
            ["mcp"] => ["--folder", "--allow-unknown-version"],
            ["sensors"] => ["--output", "--seconds"],
            _ => throw new ArgumentException("Unknown command."),
        });
    }

    public string? this[string option] => _options.GetValueOrDefault(option);

    public bool Has(string option) => _options.ContainsKey(option);

    /// <exception cref="ArgumentException">The command does not know one of the options.</exception>
    private void Allow(params string[] options)
    {
        if (_options.Keys.Except(options).FirstOrDefault() is { } unknown)
            throw new ArgumentException($"Unknown option for this command: {unknown}");
    }

    public int Seconds(int defaultValue) => this["--seconds"] switch
    {
        null => defaultValue,
        var text when int.TryParse(text, out var seconds) && seconds is >= 1 and <= 3600 => seconds,
        _ => throw new ArgumentException("--seconds must be from 1 to 3600."),
    };
}
