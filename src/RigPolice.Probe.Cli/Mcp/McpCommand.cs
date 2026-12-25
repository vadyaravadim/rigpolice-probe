using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Core.Pc;

namespace RigPolice.Probe.Cli.Mcp;

/// <summary>Serves the tools to an AI client over standard input and output. There is no network connection.</summary>
internal static class McpCommand
{
    private const string Instructions = """
        RigPolice Probe reads facts about this Windows PC. It cannot change the BIOS or Windows, so the user changes settings.
        To compare a change: take a snapshot under load, let the user change one setting and reboot, take another snapshot
        under the same load, then compare them. Two snapshots do not separate an effect from noise.
        If "verified" is false or missing, tell the user that values on this board were not checked and may be wrong.
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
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
        Directory.CreateDirectory(folder);

        var tools = new ProbeTools(
            new SnapshotFolder(folder),
            seconds => SnapshotCommands.Take(imagePath, seconds, allowUnknownVersion),
            PcInfo.Read);

        await using var server = McpServer.Create(new StdioServerTransport("rigprobe"), CreateOptions(tools));
        await server.RunAsync();
        return ExitCode.Success;
    }

    /// <summary>A desktop client can pass a setting as a variable, but cannot leave out an option.</summary>
    internal static bool AllowsUnknownVersion(bool option, string? variable) => option || variable == "true";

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

    internal static McpServerOptions CreateOptions(ProbeTools tools)
    {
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
        };
    }
}
