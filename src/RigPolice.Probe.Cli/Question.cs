namespace RigPolice.Probe.Cli;

internal static class Question
{
    public static bool Ask(string text, TextReader input, TextWriter output)
    {
        output.Write($"{text} [y/N] ");
        return input.ReadLine()?.Trim().ToUpperInvariant() is "Y" or "YES";
    }
}
