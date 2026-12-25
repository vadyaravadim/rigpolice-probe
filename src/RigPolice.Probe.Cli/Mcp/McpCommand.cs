using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Core.Pc;

namespace RigPolice.Probe.Cli.Mcp;

/// <summary>Serves the tools to an AI client over standard input and output. There is no network connection.</summary>
internal static partial class McpCommand
{
    private const string Instructions = """
        RigPolice Probe reads facts about this Windows PC. It cannot change the BIOS or Windows, so the user changes settings.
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
    public static async Task<int> Run(string folder, string? image, bool allowUnknownVersion)
    {
        var imagePath = GetImagePath(image);
        allowUnknownVersion = AllowsUnknownVersion(
            allowUnknownVersion, Environment.GetEnvironmentVariable("RIGPROBE_ALLOW_UNKNOWN_VERSION"));
        folder = Directory.CreateDirectory(folder).FullName;

        var tools = new ProbeTools(
            new SnapshotFolder(folder),
            (seconds, onSecond, cancellationToken) =>
                SnapshotCommands.Take(imagePath, seconds, allowUnknownVersion, onSecond, cancellationToken),
            PcInfo.Read,
            GetSnapshotCommand(Environment.ProcessPath ?? "rigprobe", imagePath, allowUnknownVersion));

        await using var server = McpServer.Create(new StdioServerTransport("rigprobe"), CreateOptions(tools));
        await server.RunAsync();
        return ExitCode.Success;
    }

    /// <summary>A desktop client can pass a setting as a variable, but cannot leave out an option.</summary>
    internal static bool AllowsUnknownVersion(bool option, string? variable) => option || variable == "true";

    internal static string GetSnapshotCommand(string program, string? image, bool allowUnknownVersion) =>
        $"& {QuoteForPowerShell(program)} snapshot"
        + (image is null ? "" : $" {QuoteForPowerShell(Path.GetFullPath(image))}")
        + (allowUnknownVersion ? " --allow-unknown-version" : "");

    internal static string QuoteForPowerShell(string path) => $"'{PowerShellQuotes().Replace(path, "$0$0")}'";

    [GeneratedRegex("['‘’‚‛]")]
    private static partial Regex PowerShellQuotes();

    /// <summary>
    /// A desktop client passes its placeholder text as it is when the user leaves the optional image empty.
    /// </summary>
    /// <exception cref="FileNotFoundException">The image does not exist.</exception>
    internal static string? GetImagePath(string? image)
    {
        if (string.IsNullOrEmpty(image) || image == "${user_config.image}")
            return null;
        if (!File.Exists(image))
            throw new FileNotFoundException($"There is no BIOS image at {image}.");
        return image;
    }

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
                Version = typeof(McpCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0",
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
