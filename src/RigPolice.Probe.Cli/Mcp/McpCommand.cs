using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;

namespace RigPolice.Probe.Cli.Mcp;

/// <summary>Serves the tools to an AI client over standard input and output. There is no network connection.</summary>
internal static partial class McpCommand
{
    private const string Instructions = """
        RigPolice Probe reads facts about this Windows PC. It cannot change the BIOS or Windows, so the user changes settings.
        For two unpacked BIOS files, use compare_bios_images with the names the user provides, not a live snapshot.
        To compare a change: take a snapshot under load, let the user change one setting and reboot, take another snapshot
        under the same load, then compare them. Two snapshots do not separate an effect from noise.
        If "verified" is not true, tell the user that values on this board were not checked and may be wrong.
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    [SupportedOSPlatform("windows")]
    public static async Task<int> Run(string? folder, bool allowUnknownVersion)
    {
        allowUnknownVersion = AllowsUnknownVersion(
            allowUnknownVersion, Environment.GetEnvironmentVariable("RIGPROBE_ALLOW_UNKNOWN_VERSION"));
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "rigprobe");
        folder = Directory.CreateDirectory(folder ?? Path.Combine(home, "snapshots")).FullName;
        var biosFolder = new BiosFolder(Directory.CreateDirectory(Path.Combine(home, "bios")).FullName, allowUnknownVersion);
        var program = Environment.ProcessPath ?? throw new InvalidOperationException("The path of rigprobe is unknown.");

        var tools = new ProbeTools(
            new SnapshotFolder(folder), biosFolder,
            (image, seconds, onSecond, cancellationToken) => Environment.IsPrivilegedProcess
                ? Task.Run(
                    () => SnapshotCommands.Take(image, seconds, allowUnknownVersion, onSecond, cancellationToken), cancellationToken)
                : Task.Run(
                    () => ElevatedSnapshot.Receive(
                        pipe => ElevatedSnapshot.Start(
                            program,
                            [.. GetSnapshotArguments(image, allowUnknownVersion), "--seconds", $"{seconds}", "--pipe", pipe]),
                        onSecond, cancellationToken),
                    cancellationToken),
            PcInfo.Read,
            () => biosFolder.Find(BoardInfo.Read()),
            image => GetSnapshotCommand(program, image, allowUnknownVersion));

        await using var server = McpServer.Create(new StdioServerTransport("rigprobe"), CreateOptions(tools));
        await server.RunAsync();
        return ExitCode.Success;
    }

    /// <summary>A desktop client can pass a setting as a variable, but cannot leave out an option.</summary>
    internal static bool AllowsUnknownVersion(bool option, string? variable) => option || variable == "true";

    internal static string[] GetSnapshotArguments(string? image, bool allowUnknownVersion) =>
        ["snapshot", .. image is null ? [] : new[] { image }, .. allowUnknownVersion ? ["--allow-unknown-version"] : Array.Empty<string>()];

    internal static string GetSnapshotCommand(string program, string? image, bool allowUnknownVersion) =>
        $"& {QuoteForPowerShell(program)} {string.Join(' ', GetSnapshotArguments(
            image is null ? null : QuoteForPowerShell(image), allowUnknownVersion))}";

    internal static string QuoteForPowerShell(string path) => $"'{PowerShellQuotes().Replace(path, "$0$0")}'";

    [GeneratedRegex("['‘’‚‛]")]
    private static partial Regex PowerShellQuotes();

    internal static McpServerOptions CreateOptions(ProbeTools tools, TimeProvider? time = null)
    {
        var calls = new ToolCalls(time ?? TimeProvider.System);
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var method in typeof(ProbeTools).GetMethods().Where(m => m.IsDefined(typeof(McpServerToolAttribute))))
            collection.Add(McpServerTool.Create(method, tools, new McpServerToolCreateOptions { SerializerOptions = JsonOptions }));

        return new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "rigprobe",
                Title = "RigPolice Probe",
                Version = ProbeVersion.Full,
            },
            ServerInstructions = Instructions,
            ToolCollection = collection,
            Filters = new McpServerFilters
            {
                Request = new McpRequestFilters { ListToolsFilters = [AllowCaching], CallToolFilters = [calls.Wrap] },
            },
        };
    }

    private static McpRequestHandler<ListToolsRequestParams, ListToolsResult> AllowCaching(
        McpRequestHandler<ListToolsRequestParams, ListToolsResult> next) => async (request, cancellationToken) =>
    {
        var result = await next(request, cancellationToken);
        result.TimeToLive = TimeSpan.FromHours(1);
        result.CacheScope = CacheScope.Public;
        return result;
    };
}
