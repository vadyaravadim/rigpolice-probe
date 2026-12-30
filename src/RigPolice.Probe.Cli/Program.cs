using RigPolice.Probe.Cli;

if (Arguments.AskForHelp(args))
{
    Console.WriteLine(Commands.Usage);
    return ExitCode.Success;
}

if (args is ["--version"])
{
    Console.WriteLine(ProbeVersion.WithoutCommit);
    return ExitCode.Success;
}

try
{
    var arguments = new Arguments(args);
    return await Commands.Find(arguments).Run(arguments);
}
catch (ArgumentException exception)
{
    Console.Error.WriteLine($"{exception.Message} Run rigprobe --help to see the commands.");
    return ExitCode.Failure;
}
catch (UnauthorizedAccessException exception)
{
    Console.Error.WriteLine($"{exception.Message} Run rigprobe from an elevated terminal.");
    return ExitCode.NeedsAdministrator;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Error: {exception.Message}");
    return ExitCode.Failure;
}
