using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Cli;

internal static class ElevatedSnapshot
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10), ExitTimeout = TimeSpan.FromSeconds(30);

    private sealed record Message(int? Second = null, Snapshot? Snapshot = null, string? Error = null);

    [SupportedOSPlatform("windows")]
    public static async Task Start(string program, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        Process? started;
        try
        {
            started = Process.Start(start);
        }
        catch (Win32Exception exception)
        {
            throw new UnauthorizedAccessException($"Windows did not give Probe administrator rights: {exception.Message}", exception);
        }

        using var process = started ?? throw new InvalidOperationException("Windows did not start Probe.");
        await process.WaitForExitAsync();
    }

    public static async Task<Snapshot> Receive(Func<string, Task> start, Action<int> onSecond, CancellationToken cancellationToken)
    {
        var name = $"rigprobe-{Guid.NewGuid():N}";
        var exited = Task.CompletedTask;
        try
        {
            await using var pipe = new NamedPipeServerStream(
                name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var connected = pipe.WaitForConnectionAsync(cancellationToken);
            exited = start(name);

            if (await Task.WhenAny(connected, exited) == exited)
            {
                await exited;
                if (!pipe.IsConnected)
                    throw new InvalidOperationException("Probe stopped before it took the snapshot.");
            }

            await connected;
            return await Read(pipe, onSecond, cancellationToken);
        }
        finally
        {
            await Task.WhenAny(exited, Task.Delay(ExitTimeout, CancellationToken.None));
        }
    }

    private static async Task<Snapshot> Read(Stream pipe, Action<int> onSecond, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(pipe);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            switch (JsonSerializer.Deserialize<Message>(line))
            {
                case { Error: { } error }:
                    throw new InvalidOperationException(error);
                case { Snapshot: { } snapshot }:
                    return snapshot;
                case { Second: { } second }:
                    onSecond(second);
                    break;
            }
        }

        throw new InvalidOperationException("Probe stopped before it finished the snapshot.");
    }

    public static int Send(string name, Func<Action<int>, Snapshot> take)
    {
        using var pipe = new NamedPipeClientStream(
            ".", name, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Anonymous);
        pipe.Connect(ConnectTimeout);
        using var writer = new StreamWriter(pipe) { AutoFlush = true };

        try
        {
            Write(new Message(Snapshot: take(second => Write(new Message(Second: second)))));
            return ExitCode.Success;
        }
        catch (Exception exception) when (pipe.IsConnected)
        {
            Write(new Message(Error: exception.Message));
            return ExitCode.Failure;
        }

        void Write(Message message) => writer.WriteLine(JsonSerializer.Serialize(message));
    }
}
