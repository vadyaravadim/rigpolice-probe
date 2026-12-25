using System.IO.Pipelines;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Cli.Mcp;
using RigPolice.Probe.Core.Firmware;
using RigPolice.Probe.Core.Pc;
using RigPolice.Probe.Core.Sensors;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public sealed class McpTests : IDisposable
{
    private readonly string _path = Directory.CreateTempSubdirectory("rigprobe").FullName;

    public void Dispose() => Directory.Delete(_path, recursive: true);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("${user_config.image}")]
    public void Starts_without_a_bios_image_when_the_client_leaves_it_empty(string? image) =>
        Assert.Null(McpCommand.GetImagePath(image));

    [Fact]
    public void Uses_a_bios_image_that_exists()
    {
        var image = Path.Combine(_path, "bios.rom");
        File.WriteAllText(image, "");

        Assert.Equal(image, McpCommand.GetImagePath(image));
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, "false", false)]
    [InlineData(false, "true", true)]
    [InlineData(true, null, true)]
    public void Unknown_version_is_accepted_only_when_asked(bool option, string? variable, bool expected) =>
        Assert.Equal(expected, McpCommand.AllowsUnknownVersion(option, variable));

    [Fact]
    public void Refuses_a_bios_image_that_does_not_exist() =>
        Assert.Throws<FileNotFoundException>(() => McpCommand.GetImagePath(Path.Combine(Path.GetTempPath(), "no-such-image.rom")));

    [Fact]
    public void Every_tool_has_a_title() =>
        Assert.All(
            typeof(ProbeTools).GetMethods().SelectMany(m => m.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)),
            tool => Assert.False(string.IsNullOrEmpty(((ModelContextProtocol.Server.McpServerToolAttribute)tool).Title)));

    [Fact]
    public async Task Client_takes_and_compares_snapshots()
    {
        decimal loadline = 50;
        await using var session = await Session.Start(CreateTools(_ => Create(loadline)));

        Assert.Equal(
            ["compare_snapshots", "find_settings", "list_snapshots", "read_hardware", "read_sensors", "take_snapshot"],
            (await session.Client.ListToolsAsync()).Select(t => t.Name).Order());

        await session.Call("take_snapshot", new() { ["name"] = "before", ["seconds"] = 1 });
        loadline = 80;
        await session.Call("take_snapshot", new() { ["name"] = "after", ["seconds"] = 1 });

        var found = await session.Call("find_settings", new() { ["snapshot"] = "after", ["text"] = "LOADLINE" });
        Assert.Contains("\"value\":80", found);
        var comparison = await session.Call("compare_snapshots", new() { ["before"] = "before", ["after"] = "after" });
        Assert.Contains("\"before\":\"50\",\"after\":\"80\"", comparison);
    }

    [Fact]
    public async Task Missing_rights_are_explained_to_the_client()
    {
        await using var session = await Session.Start(CreateTools(_ => throw new UnauthorizedAccessException("Needs rights.")));

        var result = await session.Client.CallToolAsync("take_snapshot", new Dictionary<string, object?> { ["name"] = "x" });

        Assert.True(result.IsError);
        Assert.Contains("administrator terminal", Assert.IsType<TextContentBlock>(result.Content[0]).Text);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData(@"C:\secret")]
    [InlineData("a.b")]
    [InlineData("name\n")]
    [InlineData("")]
    public void Names_cannot_leave_the_folder(string name)
    {
        var folder = new SnapshotFolder(_path);

        Assert.Throws<McpException>(() => folder.Load(name));
        Assert.Throws<McpException>(() => folder.GetNewFile(name));
    }

    [Fact]
    public async Task Existing_snapshot_is_not_replaced()
    {
        var taken = 0;
        var tools = CreateTools(_ => { taken++; return Create(50); });
        await tools.TakeSnapshot("one", 1);

        await Assert.ThrowsAsync<McpException>(() => tools.TakeSnapshot("one", 1));
        Assert.Equal(1, taken);
    }

    [Fact]
    public void List_skips_other_files()
    {
        File.WriteAllText(Path.Combine(_path, "package.json"), "{}");
        Create(50).Save(Path.Combine(_path, "one.json"));

        Assert.Equal("one", Assert.Single(CreateTools(_ => Create(50)).ListSnapshots()).Name);
    }

    private ProbeTools CreateTools(Func<int, Snapshot> take) =>
        new(new SnapshotFolder(_path), take, () => new PcInfo([], [], []));

    private static Snapshot Create(decimal loadline)
    {
        var location = new BiosSettingLocation("CpuSetup", Guid.Empty, 8, 2, 2, false);
        var setting = new BiosSetting("CPU AC LOADLINE", "", ["Overclocking"], BiosSettingKind.Number, location, []);
        return Snapshot.Create(
            new BoardInfo("MSI", "Board", "1", "01/01/2026"), [new BiosSettingValue(setting, loadline, null)], 1,
            [new SensorSummary("CPU", "Load", "CPU Total", "%", 1, 1, 1)]);
    }

    /// <summary>A real client and server that talk through memory instead of standard input and output.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly McpServer _server;
        private readonly Task _running;

        public McpClient Client { get; }

        private Session(McpServer server, Task running, McpClient client) =>
            (_server, _running, Client) = (server, running, client);

        public static async Task<Session> Start(ProbeTools tools)
        {
            Pipe toServer = new(), toClient = new();
            var server = McpServer.Create(
                new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), McpCommand.CreateOptions(tools));
            var running = server.RunAsync();
            var client = await McpClient.CreateAsync(
                new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));
            return new Session(server, running, client);
        }

        public async Task<string> Call(string tool, Dictionary<string, object?> arguments)
        {
            var result = await Client.CallToolAsync(tool, arguments);
            var text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
            Assert.False(result.IsError == true, text);
            JsonDocument.Parse(text).Dispose();
            return text;
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await _server.DisposeAsync();
            await _running;
        }
    }
}
