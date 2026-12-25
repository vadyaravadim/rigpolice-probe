using System.IO.Pipelines;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RigPolice.Probe.Cli;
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

    [Fact]
    public void Finds_the_image_of_the_installed_bios()
    {
        File.WriteAllText(Path.Combine(_path, "readme.txt"), "not an image");
        var image = Path.Combine(Directory.CreateDirectory(Path.Combine(_path, "7E13v1C")).FullName, "E7E13IMS.1C0");
        File.WriteAllBytes(image, TestImage.Create());

        var found = new BiosFolder(_path, false).Find(Installed("1.C0", "08/25/2026"));

        Assert.Equal(image, found.Path);
        Assert.Contains(image, found.Note);
    }

    [Theory]
    [InlineData("1.C0")]
    [InlineData("4.70")]
    public void Several_matching_images_are_refused(string version)
    {
        File.WriteAllBytes(Path.Combine(_path, "first.rom"), TestImage.Create());
        File.WriteAllBytes(Path.Combine(_path, "second.rom"), TestImage.Create());

        var found = new BiosFolder(_path, true).Find(Installed(version, "08/25/2026"));

        Assert.Null(found.Path);
        Assert.Contains("first.rom", found.Note);
        Assert.Contains("second.rom", found.Note);
    }

    [Fact]
    public async Task Found_image_is_used_for_the_snapshot_and_the_manual_command()
    {
        string? used = null;
        var tools = new ProbeTools(
            new SnapshotFolder(_path),
            (image, _, _, _) =>
            {
                used = image;
                throw new UnauthorizedAccessException("Refused.");
            },
            () => new PcInfo([], [], []), () => new FoundImage(@"C:\bios.rom", "Note."),
            image => McpCommand.GetSnapshotCommand("rigprobe.exe", image, false));

        var exception = await Assert.ThrowsAsync<McpException>(() => tools.TakeSnapshot("one", 1));

        Assert.Equal(@"C:\bios.rom", used);
        Assert.Contains(@"snapshot 'C:\bios.rom' --output", exception.Message);
    }

    [Fact]
    public void Image_of_another_bios_is_not_used()
    {
        File.WriteAllBytes(Path.Combine(_path, "old.rom"), TestImage.Create());

        var found = new BiosFolder(_path, true).Find(Installed("1.D0", "12/01/2026"));

        Assert.Null(found.Path);
        Assert.Contains("1.D0", found.Note);
        Assert.Contains(_path, found.Note);
    }

    [Fact]
    public void Image_without_a_version_is_used_only_when_allowed()
    {
        var image = Path.Combine(_path, "asrock.rom");
        File.WriteAllBytes(image, TestImage.Create());
        var board = Installed("4.70", "08/25/2026");

        var refused = new BiosFolder(_path, false).Find(board);
        Assert.Null(refused.Path);
        Assert.Contains("--allow-unknown-version", refused.Note);
        Assert.Equal(image, new BiosFolder(_path, true).Find(board).Path);
    }

    [Fact]
    public async Task Snapshot_without_settings_says_how_to_add_them()
    {
        var tools = new ProbeTools(
            new SnapshotFolder(_path), (_, _, _, _) => Task.FromResult(Create(50)), () => new PcInfo([], [], []),
            () => new FoundImage(null, "Put the image here."), _ => "");

        Assert.Equal("Put the image here.", (await tools.TakeSnapshot("one", 1)).Note);
    }

    [Fact]
    public async Task Elevated_process_returns_the_snapshot_and_progress()
    {
        var seconds = new List<int>();
        var expected = Create(50) with { Pc = new PcInfo([new MemoryModule("A2", 32, "DDR5", "A-DATA", "AX5U", null, 6400, null)], [], []) };

        var snapshot = await ElevatedSnapshot.Receive(
            pipe => Task.Run(() => ElevatedSnapshot.Send(pipe, onSecond => { onSecond(1); onSecond(2); return expected; })),
            seconds.Add, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal([1, 2], seconds);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(snapshot));
    }

    [Fact]
    public async Task Elevated_process_returns_its_error()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ElevatedSnapshot.Receive(
            pipe => Task.Run(() => ElevatedSnapshot.Send(pipe, _ => throw new InvalidDataException("Wrong image."))),
            _ => { }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Equal("Wrong image.", exception.Message);
    }

    [Fact]
    public async Task Elevated_process_that_stops_early_is_reported() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => ElevatedSnapshot.Receive(
            _ => Task.CompletedTask, _ => { }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

    [Fact]
    public async Task Refused_rights_reach_the_caller() =>
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ElevatedSnapshot.Receive(
            _ => Task.FromException(new UnauthorizedAccessException()), _ => { }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

    [Fact]
    public async Task Cancelled_elevated_process_stops_measuring()
    {
        using var cancellation = new CancellationTokenSource();
        Task? sending = null;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ElevatedSnapshot.Receive(
            pipe => sending = Task.Run(() => ElevatedSnapshot.Send(pipe, onSecond =>
            {
                while (true)
                    onSecond(1);
            })),
            _ => cancellation.Cancel(), cancellation.Token).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.True(sending!.IsCompleted);
        await Assert.ThrowsAnyAsync<IOException>(() => sending);
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, "false", false)]
    [InlineData(false, "true", true)]
    [InlineData(true, null, true)]
    public void Unknown_version_is_accepted_only_when_asked(bool option, string? variable, bool expected) =>
        Assert.Equal(expected, McpCommand.AllowsUnknownVersion(option, variable));

    [Fact]
    public void Every_tool_has_a_title() =>
        Assert.All(
            typeof(ProbeTools).GetMethods().SelectMany(m => m.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)),
            tool => Assert.False(string.IsNullOrEmpty(((ModelContextProtocol.Server.McpServerToolAttribute)tool).Title)));

    [Fact]
    public async Task Client_takes_and_compares_snapshots()
    {
        decimal loadline = 50;
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(loadline)));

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
        await using var session = await Session.Start(CreateTools((_, _, _) => throw new UnauthorizedAccessException("Needs rights.")));

        var result = await session.Client.CallToolAsync("take_snapshot", new Dictionary<string, object?> { ["name"] = "x" });

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        var command = $"& 'rigprobe.exe' snapshot --output '{Path.Combine(_path, "x.json")}' --seconds 10";
        Assert.Contains(command, text);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Fact]
    public void Snapshot_command_repeats_the_server_options() =>
        Assert.Equal(
            @"& 'C:\User''s tools\rigprobe.exe' snapshot 'C:\bios.rom' --allow-unknown-version",
            McpCommand.GetSnapshotCommand(@"C:\User's tools\rigprobe.exe", @"C:\bios.rom", true));

    [Fact]
    public async Task Cancelled_snapshot_stops_and_is_not_saved()
    {
        var started = new TaskCompletionSource();
        var stopped = new TaskCompletionSource();
        await using var session = await Session.Start(CreateTools((seconds, _, cancellationToken) =>
        {
            if (seconds == 1)
                return Create(50);
            started.SetResult();
            cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            stopped.SetResult();
            cancellationToken.ThrowIfCancellationRequested();
            return Create(50);
        }));
        using var cancellation = new CancellationTokenSource();

        var call = session.Client.CallToolAsync(
            "take_snapshot", new Dictionary<string, object?> { ["name"] = "long", ["seconds"] = 120 },
            cancellationToken: cancellation.Token).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Fact]
    public async Task Next_snapshot_can_start_after_a_cancelled_one()
    {
        using var cancellation = new CancellationTokenSource();
        var tools = CreateTools((_, _, cancellationToken) =>
        {
            cancellation.Cancel();
            return Create(50);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => tools.TakeSnapshot("one", 1, cancellationToken: cancellation.Token));
        Assert.Empty(Directory.GetFiles(_path));
        await tools.TakeSnapshot("one", 1);
        Assert.Single(Directory.GetFiles(_path));
    }

    [Fact]
    public async Task Measured_seconds_are_reported()
    {
        var reported = new List<ProgressNotificationValue>();
        var tools = CreateTools((seconds, onSecond, _) =>
        {
            for (var i = 1; i <= seconds; i++)
                onSecond(i);
            return Create(50);
        });

        await tools.TakeSnapshot("one", 3, new ListProgress(reported));

        Assert.Equal([1f, 2f, 3f], reported.Select(r => r.Progress));
        Assert.All(reported, r => Assert.Equal(3f, r.Total));
    }

    [Fact]
    public async Task Client_receives_progress()
    {
        var received = new TaskCompletionSource<ProgressNotificationValue>();
        await using var session = await Session.Start(CreateTools((_, onSecond, _) =>
        {
            onSecond(1);
            received.Task.Wait(TimeSpan.FromSeconds(10));
            return Create(50);
        }));

        await session.Client.CallToolAsync(
            "take_snapshot", new Dictionary<string, object?> { ["name"] = "one", ["seconds"] = 2 },
            new ActionProgress(received.SetResult));

        Assert.Equal("Measured 1 of 2 s", (await received.Task.WaitAsync(TimeSpan.FromSeconds(10))).Message);
    }

    [Theory]
    [InlineData("{}", "\"snapshot\" is required")]
    [InlineData("""{"snapshot":null,"text":"x"}""", "\"snapshot\" has a wrong type")]
    [InlineData("""{"snapshot":"one","text":"x","includeHelp":"maybe"}""", "\"includeHelp\" has a wrong type")]
    [InlineData("""{"snapshot":"one","text":"x","help":true}""", "no argument \"help\"")]
    public async Task Wrong_arguments_are_explained_to_the_client(string arguments, string expected)
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        var result = await session.Client.CallToolAsync(
            "find_settings", JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments));

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        Assert.Contains("Wrong arguments", text);
        Assert.Contains(expected, text);
    }

    [Fact]
    public async Task Number_sent_as_text_is_accepted()
    {
        var measured = 0;
        await using var session = await Session.Start(CreateTools((seconds, _, _) => { measured = seconds; return Create(50); }));

        await session.Call("take_snapshot", new() { ["name"] = "one", ["seconds"] = "60" });

        Assert.Equal(60, measured);
    }

    [Fact]
    public async Task Failed_save_does_not_ask_for_administrator_rights()
    {
        Directory.CreateDirectory(Path.Combine(_path, "one.json"));
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        var result = await session.Client.CallToolAsync("take_snapshot", new Dictionary<string, object?> { ["name"] = "one" });

        Assert.True(result.IsError);
        Assert.DoesNotContain("administrator", Assert.IsType<TextContentBlock>(result.Content[0]).Text);
    }

    [Fact]
    public void Failed_save_keeps_the_old_file()
    {
        var file = Path.Combine(_path, "one.json");
        File.WriteAllText(file, "old");
        var snapshot = Create(50) with { Sensors = [new SensorSummary("CPU", "Load", "Total", "%", double.NaN, 1, 1)] };

        Assert.ThrowsAny<Exception>(() => snapshot.Save(file));
        Assert.Equal("old", File.ReadAllText(file));
    }

    [Fact]
    public void Long_setting_lists_are_cut_and_say_so()
    {
        CreateMany(1).Save(Path.Combine(_path, "one.json"));
        CreateMany(2).Save(Path.Combine(_path, "two.json"));
        var tools = CreateTools((_, _, _) => Create(50));

        var found = tools.FindSettings("one", "setting");
        Assert.Equal((60, 50), (found.Total, found.Settings.Count));
        var comparison = tools.CompareSnapshots("one", "two");
        Assert.Equal((60, 50), (comparison.TotalSettings, comparison.Settings?.Count));
        Assert.Equal(1, tools.CompareSnapshots("one", "two", "setting 59").TotalSettings);

        static Snapshot CreateMany(decimal value) => Snapshot.Create(
            new BoardInfo("MSI", "Board", "1", "01/01/2026"),
            Enumerable.Range(0, 60).Select(i => new BiosSettingValue(
                new BiosSetting($"Setting {i}", "", ["Menu"], BiosSettingKind.Number,
                    new BiosSettingLocation("CpuSetup", Guid.Empty, 120, i * 2, 2, false), []), value, null)));
    }

    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task Internal_failures_keep_their_message(Type type)
    {
        var failure = (Exception)Activator.CreateInstance(type, "Library failed.")!;
        await using var session = await Session.Start(CreateTools((_, _, _) => throw failure));

        var result = await session.Client.CallToolAsync("take_snapshot", new Dictionary<string, object?> { ["name"] = "x" });

        var text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        Assert.Contains("Library failed.", text);
        Assert.DoesNotContain("Wrong arguments", text);
    }

    [Fact]
    public async Task Nothing_is_reported_after_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var reported = new List<ProgressNotificationValue>();
        var tools = CreateTools((_, onSecond, _) =>
        {
            onSecond(1);
            cancellation.Cancel();
            onSecond(2);
            return Create(50);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => tools.TakeSnapshot("one", 2, new ListProgress(reported), cancellation.Token));

        Assert.Single(reported);
    }

    [Fact]
    public async Task Snapshot_saved_during_the_measurement_is_not_replaced()
    {
        var file = Path.Combine(_path, "one.json");
        var tools = CreateTools((_, _, _) =>
        {
            File.WriteAllText(file, "other");
            return Create(50);
        });

        await Assert.ThrowsAsync<IOException>(() => tools.TakeSnapshot("one", 1));
        Assert.Equal("other", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("a'b", "'a''b'")]
    [InlineData("a’b", "'a’’b'")]
    public void Quotes_in_paths_stay_text_in_PowerShell(string path, string expected) =>
        Assert.Equal(expected, McpCommand.QuoteForPowerShell(path));

    [Fact]
    public async Task Every_answer_follows_its_output_schema()
    {
        Create(50).Save(Path.Combine(_path, "one.json"));
        Create(80).Save(Path.Combine(_path, "two.json"));
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));
        var tools = await session.Client.ListToolsAsync();
        var calls = new Dictionary<string, Dictionary<string, object?>>
        {
            ["list_snapshots"] = [],
            ["take_snapshot"] = new() { ["name"] = "three" },
            ["find_settings"] = new() { ["snapshot"] = "one", ["text"] = "loadline", ["includeHelp"] = true },
            ["read_sensors"] = new() { ["snapshot"] = "one" },
            ["compare_snapshots"] = new() { ["before"] = "one", ["after"] = "two" },
            ["read_hardware"] = [],
        };

        foreach (var tool in tools)
        {
            var result = await session.Client.CallToolAsync(tool.Name, calls[tool.Name]);
            var schema = Assert.NotNull(tool.ProtocolTool.OutputSchema);
            AssertFollows(schema, schema, Assert.NotNull(result.StructuredContent), tool.Name);
        }
    }

    [Fact]
    public void Long_answers_are_cut_and_say_so()
    {
        var sensors = Enumerable.Range(0, 60).Select(i => new SensorSummary("Board", "Fan", $"Fan {i}", "RPM", 1, 1, 1)).ToList();
        var board = new BoardInfo("MSI", "Board", "1", "01/01/2026");
        Snapshot.Create(board, seconds: 1, sensors: sensors).Save(Path.Combine(_path, "one.json"));
        Snapshot.Create(board, seconds: 1, sensors: [.. sensors.Select(s => s with { Average = 2 })]).Save(Path.Combine(_path, "two.json"));
        var tools = CreateTools((_, _, _) => Create(50));

        var found = tools.ReadSensors("one", "fan");
        Assert.Equal((60, 50), (found.Total, found.Sensors.Count));
        var comparison = tools.CompareSnapshots("one", "two", "fan");
        Assert.Equal((60, 50), (comparison.TotalSensors, comparison.Sensors?.Count));
        for (var i = 0; i < 60; i++)
            Create(50).Save(Path.Combine(_path, $"many-{i}.json"));
        var snapshots = tools.ListSnapshots();
        Assert.Equal((62, 50), (snapshots.Total, snapshots.Snapshots.Count));
        Assert.Equal("Fan 59", Assert.Single(tools.CompareSnapshots("one", "two", "fan 59").Sensors!).Name);
    }

    [Fact]
    public async Task Tool_list_can_be_cached()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        var result = await session.Client.ListToolsAsync(new ListToolsRequestParams());

        Assert.Equal(TimeSpan.FromHours(1), result.TimeToLive);
        Assert.Equal(CacheScope.Public, result.CacheScope);
    }

    [Fact]
    public async Task Calls_are_limited_per_minute()
    {
        var time = new ManualTime();
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)), time);
        for (var i = 0; i < ToolCalls.MaxPerMinute; i++)
            await session.Call("list_snapshots", []);

        Assert.True((await session.Client.CallToolAsync("list_snapshots")).IsError);
        time.Now += TimeSpan.FromMinutes(1);
        await session.Call("list_snapshots", []);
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
        var tools = CreateTools((_, _, _) => { taken++; return Create(50); });
        await tools.TakeSnapshot("one", 1);

        await Assert.ThrowsAsync<McpException>(() => tools.TakeSnapshot("one", 1));
        Assert.Equal(1, taken);
    }

    [Fact]
    public void List_skips_other_files()
    {
        File.WriteAllText(Path.Combine(_path, "package.json"), "{}");
        Create(50).Save(Path.Combine(_path, "one.json"));

        Assert.Equal("one", Assert.Single(CreateTools((_, _, _) => Create(50)).ListSnapshots().Snapshots).Name);
    }

    private static BoardInfo Installed(string version, string date) => new("MSI", "Board", version, date);

    private ProbeTools CreateTools(Func<int, Action<int>, CancellationToken, Snapshot> take) => new(
        new SnapshotFolder(_path),
        (_, seconds, onSecond, cancellationToken) => Task.Run(() => take(seconds, onSecond, cancellationToken), cancellationToken),
        () => new PcInfo([new MemoryModule("A2", 32, "DDR5", "A-DATA", "AX5U", null, 6400, null)], [], []),
        () => new FoundImage(null, null),
        image => McpCommand.GetSnapshotCommand("rigprobe.exe", image, false));

    private static void AssertFollows(JsonElement root, JsonElement schema, JsonElement value, string path)
    {
        if (schema.TryGetProperty("$ref", out var reference))
        {
            schema = root;
            foreach (var part in reference.GetString()!.Split('/').Skip(1))
                schema = schema.ValueKind == JsonValueKind.Array ? schema[int.Parse(part)] : schema.GetProperty(part);
        }

        if (schema.TryGetProperty("type", out var type))
        {
            var allowed = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()) : [type.GetString()];
            var actual = value.ValueKind switch
            {
                JsonValueKind.True or JsonValueKind.False => "boolean",
                JsonValueKind.Number => value.TryGetInt64(out _) && allowed.Contains("integer") ? "integer" : "number",
                var kind => kind.ToString().ToLowerInvariant(),
            };
            Assert.True(allowed.Contains(actual), $"{path} is {actual}, not {type}");
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                Assert.All(required.EnumerateArray(), name => Assert.True(value.TryGetProperty(name.GetString()!, out _), $"{path} has no {name}"));
            foreach (var field in value.EnumerateObject())
                AssertFollows(root, schema.GetProperty("properties").GetProperty(field.Name), field.Value, $"{path}.{field.Name}");
        }

        if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                AssertFollows(root, schema.GetProperty("items"), item, $"{path}[]");
    }

    private sealed class ListProgress(List<ProgressNotificationValue> values) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value) => values.Add(value);
    }

    private sealed class ActionProgress(Action<ProgressNotificationValue> action) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value) => action(value);
    }

    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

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

        public static async Task<Session> Start(ProbeTools tools, TimeProvider? time = null)
        {
            Pipe toServer = new(), toClient = new();
            var server = McpServer.Create(
                new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), McpCommand.CreateOptions(tools, time));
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
