using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace RigPolice.Probe.Cli;

internal static unsafe partial class ShellProcess
{
    private const uint NoCloseProcess = 0x40, NoAsync = 0x100, NoErrorUi = 0x400, NoZoneChecks = 0x800000;

    [SupportedOSPlatform("windows")]
    public static Task Run(string program, IEnumerable<string> arguments, string verb)
    {
        var commandLine = string.Join(' ', arguments.Select(argument => $"\"{argument}\""));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var exited = new ManualResetEvent(false);
                exited.SafeWaitHandle = Start(program, commandLine, verb);
                exited.WaitOne();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static SafeWaitHandle Start(string program, string arguments, string verb)
    {
        fixed (char* file = program, parameters = arguments, action = verb)
        {
            var info = new ExecuteInfo
            {
                Size = (uint)sizeof(ExecuteInfo),
                Mask = NoCloseProcess | NoAsync | NoErrorUi | NoZoneChecks,
                Verb = action,
                File = file,
                Parameters = parameters,
            };
            if (!ShellExecute(ref info))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            return info.Process != 0
                ? new SafeWaitHandle(info.Process, ownsHandle: true)
                : throw new InvalidOperationException("Windows did not start Probe.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExecuteInfo
    {
        public uint Size;
        public uint Mask;
        public nint Window;
        public char* Verb;
        public char* File;
        public char* Parameters;
        public char* Directory;
        public int Show;
        public nint Instance;
        public nint IdList;
        public char* Class;
        public nint ClassKey;
        public uint HotKey;
        public nint Monitor;
        public nint Process;
    }

    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteExW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShellExecute(ref ExecuteInfo info);
}
