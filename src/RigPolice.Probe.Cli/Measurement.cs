namespace RigPolice.Probe.Cli;

internal static class Measurement
{
    internal const string LockName = @"Global\RigPoliceProbe.Measurement";

    public static IDisposable Start(string name = LockName)
    {
        try
        {
            var running = new Mutex(false, name, out var isFirst);
            if (isFirst)
                return running;

            running.Dispose();
        }
        catch (UnauthorizedAccessException)
        {
        }

        throw new InvalidOperationException(
            "Another Probe measurement is running on this PC, so this one was not started. Try again when it is finished.");
    }
}
