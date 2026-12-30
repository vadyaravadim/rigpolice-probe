using System.IO.Pipelines;
using System.Runtime.Versioning;
using System.Security.AccessControl;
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
    private readonly string _lock = $@"Local\{Guid.NewGuid()}";

    public void Dispose() => Directory.Delete(_path, recursive: true);

    [Fact]
    public async Task Compares_explicit_images_offline_in_argument_order()
    {
        var subfolder = Directory.CreateDirectory(Path.Combine(_path, "update"));
        File.WriteAllBytes(Path.Combine(subfolder.FullName, "first.rom"), TestImage.Create(TestImage.Smbios("Board", "1.C0"), 110, 50));
        var second = TestImage.Create(TestImage.Smbios("Board", "1.B0"), 80, 60, compress: false);
        var help = second.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes("Sets the AC loadline."));
        System.Text.Encoding.Unicode.GetBytes("Sets the AC loadline!").CopyTo(second, help);
        File.WriteAllBytes(Path.Combine(_path, "second.rom"), second);
        await using var session = await Session.Start(CreateTools((_, _, _) => throw new InvalidOperationException()));

        var result = await session.Call("compare_bios_images", new() { ["before"] = "update/first.rom", ["after"] = "second.rom" });

        using var json = JsonDocument.Parse(result);
        var root = json.RootElement;
        Assert.Equal("1.C0", root.GetProperty("before").GetProperty("biosVersion").GetString());
        Assert.Equal("1.B0", root.GetProperty("after").GetProperty("biosVersion").GetString());
        Assert.Equal(4, root.GetProperty("standardCompared").GetInt32());
        Assert.Equal(2, root.GetProperty("manufacturingCompared").GetInt32());
        var change = Assert.Single(root.GetProperty("changes").EnumerateArray());
        Assert.Equal("CPU AC Loadline", change.GetProperty("name").GetString());
        Assert.Equal("high", change.GetProperty("confidence").GetString());
        Assert.Equal(110, change.GetProperty("default").GetProperty("before").GetProperty("value").GetInt32());
        Assert.Equal(80, change.GetProperty("default").GetProperty("after").GetProperty("value").GetInt32());
        Assert.Equal(60, change.GetProperty("manufacturingDefault").GetProperty("after").GetProperty("value").GetInt32());
        Assert.False(change.TryGetProperty("configured", out _));
        var entry = Assert.Single(root.GetProperty("menu").EnumerateArray());
        Assert.Equal("help", entry.GetProperty("kind").GetString());
        Assert.Equal("Sets the AC loadline.", entry.GetProperty("before")[0].GetString());
        Assert.Equal("Sets the AC loadline!", entry.GetProperty("after")[0].GetString());
        var schema = Assert.NotNull((await session.Client.ListToolsAsync()).Single(t => t.Name == "compare_bios_images").ProtocolTool.OutputSchema);
        AssertFollows(schema, schema, root, "compare_bios_images");

        using var next = JsonDocument.Parse(await session.Call("compare_bios_images",
            new() { ["before"] = @"update\first.rom", ["after"] = "second.rom", ["skip"] = 1 }));
        Assert.Equal(1, next.RootElement.GetProperty("totalChanges").GetInt32());
        Assert.Equal(1, next.RootElement.GetProperty("totalMenuChanges").GetInt32());
        Assert.Empty(next.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Empty(next.RootElement.GetProperty("menu").EnumerateArray());
    }

    [Theory]
    [InlineData("../first.rom")]
    [InlineData(@"..\first.rom")]
    [InlineData(@"C:\first.rom")]
    [InlineData("/first.rom")]
    [InlineData("first.rom:other")]
    [InlineData("*.rom")]
    [InlineData("missing.rom")]
    [InlineData("other.rom")]
    public async Task Rejects_unavailable_or_unrelated_images(string after)
    {
        File.WriteAllBytes(Path.Combine(_path, "first.rom"), TestImage.Create());
        File.WriteAllBytes(Path.Combine(_path, "other.rom"), TestImage.Create(TestImage.Smbios("Other", "1.B0"), 80, 60));
        await using var session = await Session.Start(CreateTools((_, _, _) => throw new InvalidOperationException()));

        var result = await session.Client.CallToolAsync("compare_bios_images", new Dictionary<string, object?>
        { ["before"] = "first.rom", ["after"] = after });

        Assert.True(result.IsError);
        Assert.Contains(after == "other.rom" ? "Different boards" : "BIOS folder", Assert.IsType<TextContentBlock>(result.Content[0]).Text);
    }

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
            new SnapshotFolder(_path), new BiosFolder(_path, false),
            (image, _, _, _) =>
            {
                used = image;
                throw new UnauthorizedAccessException("Refused.");
            },
            () => new PcInfo([], [], []), () => new FoundImage(@"C:\bios.rom", "Note."),
            image => McpCommand.GetSnapshotCommand("rigprobe.exe", image, false), () => Measurement.Start(_lock));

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
            new SnapshotFolder(_path), new BiosFolder(_path, false), (_, _, _, _) => Task.FromResult(Create(50)), () => new PcInfo([], [], []),
            () => new FoundImage(null, "Put the image here."), _ => "", () => Measurement.Start(_lock));

        Assert.Equal("Put the image here.", (await tools.TakeSnapshot("one", 1)).Note);
    }

    [Fact]
    public async Task Elevated_process_returns_the_snapshot_and_progress()
    {
        var seconds = new List<int>();
        var expected = Create(50) with
        {
            Pc = new PcInfo([new MemoryModule("A2", 32, "DDR5", "A-DATA", "AX5U", null, 6400, null)], [], []),
            Warnings = ["No driver."],
        };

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
            }), cancellation.Token),
            _ => cancellation.Cancel(), cancellation.Token).WaitAsync(TimeSpan.FromSeconds(20), CancellationToken.None));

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
            typeof(ProbeTools).GetMethods().SelectMany(m => m.GetCustomAttributes(typeof(McpServerToolAttribute), false)),
            tool => Assert.False(string.IsNullOrEmpty(((McpServerToolAttribute)tool).Title)));

    [Fact]
    public async Task Every_tool_declares_all_behavior_hints()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        Assert.All(await session.Client.ListToolsAsync(), tool =>
        {
            var hints = tool.ProtocolTool.Annotations;
            var isReadOnly = tool.Name != "take_snapshot";
            Assert.Equal(
                (isReadOnly, false, isReadOnly, false),
                (hints?.ReadOnlyHint, hints?.DestructiveHint, hints?.IdempotentHint, hints?.OpenWorldHint));
        });
    }

    [Fact]
    public async Task Compare_bios_images_declares_the_minimum_skip()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        var tool = Assert.Single(await session.Client.ListToolsAsync(), t => t.Name == "compare_bios_images");
        var skip = tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("skip");

        Assert.True(skip.TryGetProperty("minimum", out var minimum), skip.GetRawText());
        Assert.Equal(0, minimum.GetInt32());
    }

    [Fact]
    public async Task Every_tool_argument_has_a_single_type()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        Assert.All(
            (await session.Client.ListToolsAsync()).SelectMany(tool =>
                tool.ProtocolTool.InputSchema.GetProperty("properties").EnumerateObject()
                    .Select(argument => (Tool: tool.Name, Argument: argument.Name, Schema: argument.Value))),
            argument =>
            {
                Assert.True(argument.Schema.TryGetProperty("type", out var type));
                Assert.Equal(JsonValueKind.String, type.ValueKind);
            });
    }

    [Fact]
    public async Task Client_takes_and_compares_snapshots()
    {
        decimal loadline = 50;
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(loadline)));

        Assert.Equal(
            ["compare_bios_images", "compare_snapshots", "find_settings", "list_snapshots", "read_hardware", "read_sensors", "take_snapshot"],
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
    public async Task Client_receives_the_warnings_of_a_snapshot()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50) with { Warnings = ["No driver."] }));

        var taken = await session.Call("take_snapshot", new() { ["name"] = "before", ["seconds"] = 1 });
        await session.Call("take_snapshot", new() { ["name"] = "after", ["seconds"] = 1 });
        var listed = await session.Call("list_snapshots", []);
        var comparison = await session.Call("compare_snapshots", new() { ["before"] = "before", ["after"] = "after" });

        Assert.Contains("\"warnings\":[\"No driver.\"]", taken);
        Assert.Contains("\"warnings\":[\"No driver.\"]", listed);
        Assert.Contains("\"warnings\":[\"Before: No driver.\",\"After: No driver.\",\"BIOS settings were not checked against the BIOS menu on this board model, so values may be wrong.\"]", comparison);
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
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        Assert.Empty(Directory.GetFiles(_path));
    }

    [Fact]
    public async Task Next_snapshot_can_start_after_a_cancelled_one()
    {
        using var cancellation = new CancellationTokenSource();
        var tools = CreateTools((_, _, _) =>
        {
            cancellation.Cancel();
            return Create(50);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => tools.TakeSnapshot("one", 1, cancellationToken: cancellation.Token));
        Assert.Empty(Directory.GetFiles(_path));
        await tools.TakeSnapshot("one", 1, cancellationToken: CancellationToken.None);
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
        await using var session = await Session.Start(CreateTools((_, onSecond, cancellationToken) =>
        {
            onSecond(1);
            received.Task.Wait(TimeSpan.FromSeconds(10), cancellationToken);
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
    public void Cross_version_results_keep_uncertain_and_unmatched_entries_out_of_changes()
    {
        var before = Create(50);
        var setting = Assert.Single(before.Settings!);
        var after = Create(80) with { Board = before.Board with { BiosVersion = "2" } };
        (before with { Settings = [setting, setting with { Name = "XMP", Offset = 4 }] })
            .Save(Path.Combine(_path, "one.json"));
        (after with
        {
            Settings = [Assert.Single(after.Settings!), setting with { Name = "XMP", Offset = 4, Path = ["Other"] },
            setting with { Name = "Extra", Offset = 6 }]
        }).Save(Path.Combine(_path, "two.json"));
        var tools = CreateTools((_, _, _) => Create(50));

        var result = tools.CompareSnapshots("one", "two");

        Assert.Equal("High", Assert.Single(result.Settings!).Confidence);
        var report = Assert.IsType<VersionReport>(result.CrossVersion);
        Assert.Equal(("1", "2", 1, 0), (report.BeforeBios, report.AfterBios, report.HighMatches, report.MediumMatches));
        Assert.Equal(["before", "after"], report.Uncertain.Select(s => s.Side));
        Assert.Equal("Extra", Assert.Single(report.Unmatched).Name);
        var filtered = tools.CompareSnapshots("two", "one", "Extra");
        Assert.Empty(filtered.Settings!);
        Assert.Equal("before", Assert.Single(filtered.CrossVersion!.Unmatched).Side);
        Assert.Empty(filtered.CrossVersion.Uncertain);
    }

    [Fact]
    public void Cross_version_lists_share_the_setting_limit_and_warn_when_truncated()
    {
        var before = Create(50);
        var setting = Assert.Single(before.Settings!);
        var settings = Enumerable.Range(0, 51).Select(i => setting with { Name = $"Setting {i}", Offset = i }).ToList();
        (before with { Settings = settings }).Save(Path.Combine(_path, "one.json"));
        (before with
        {
            Board = before.Board with { BiosVersion = "2" },
            Settings = [.. settings.Take(50).Select(s => s with { Value = 80 })]
        }).Save(Path.Combine(_path, "two.json"));
        var tools = CreateTools((_, _, _) => Create(50));

        var result = tools.CompareSnapshots("one", "two");

        Assert.Equal(50, result.Settings!.Count);
        Assert.Equal(1, result.CrossVersion!.TotalUnmatched);
        Assert.Empty(result.CrossVersion.Unmatched);
        Assert.Contains(result.Warnings, warning => warning.Contains("50"));
        var filtered = tools.CompareSnapshots("one", "two", "Setting 50");
        Assert.Equal("Setting 50", Assert.Single(filtered.CrossVersion!.Unmatched).Name);
    }

    [Theory]
    [InlineData(125, 0)]
    [InlineData(253, 1)]
    public async Task Reports_programmed_power_changes_independently_of_auto_and_defaults(int newDefault, int changes)
    {
        const string before = """
            {
              "formatVersion":1,"board":{"vendor":"Vendor","model":"Board","biosVersion":"A"},
              "settings":[{"name":"Power Limit 1","path":["CPU"],"kind":"number","value":0,"label":"Auto",
                "help":"","variable":"Setup","offset":1,"default":{"value":125}}],
              "intelRapl":{"pl1Watts":125,"pl2Watts":253,"tauSeconds":56,"pl1Enabled":true,"pl2Enabled":true},
              "sensors":[{"device":"Processor","type":"Load","name":"CPU Total","unit":"%","min":1,"average":5,"max":10},
                {"device":"Processor","type":"Power","name":"CPU Package","unit":"W","min":20,"average":75,"max":100}]
            }
            """;
        var after = before.Replace("\"A\"", "\"B\"").Replace("\"offset\":1", "\"offset\":7")
            .Replace("\"value\":125", $"\"value\":{newDefault}").Replace("\"pl1Watts\":125", "\"pl1Watts\":253")
            .Replace("\"average\":75", "\"average\":83");
        File.WriteAllText(Path.Combine(_path, "before.json"), before);
        File.WriteAllText(Path.Combine(_path, "after.json"), after);
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        var result = await session.Call("compare_snapshots", new() { ["before"] = "before", ["after"] = "after" });

        using var json = JsonDocument.Parse(result);
        var root = json.RootElement;
        Assert.Equal(changes, root.GetProperty("totalSettings").GetInt32());
        Assert.True(root.TryGetProperty("intelRapl", out var programmed));
        Assert.Equal(125, programmed.GetProperty("before").GetProperty("pl1Watts").GetInt32());
        Assert.Equal(253, programmed.GetProperty("after").GetProperty("pl1Watts").GetInt32());
        Assert.True(programmed.GetProperty("changed").GetBoolean());
        if (changes == 1)
        {
            var setting = root.GetProperty("settings")[0];
            Assert.Equal("High", setting.GetProperty("confidence").GetString());
            Assert.Equal("Auto (0)", setting.GetProperty("before").GetString());
            Assert.Equal("Auto (0)", setting.GetProperty("after").GetString());
            Assert.Equal(253, setting.GetProperty("default").GetProperty("after").GetProperty("value").GetInt32());
            Assert.Equal(83, setting.GetProperty("relatedMeasurement").GetProperty("after").GetDouble());
        }
        var schema = Assert.NotNull((await session.Client.ListToolsAsync()).Single(t => t.Name == "compare_snapshots").ProtocolTool.OutputSchema);
        AssertFollows(schema, schema, root, "compare_snapshots");
    }

    [Fact]
    public async Task Links_package_power_even_when_the_setting_filter_excludes_sensors()
    {
        var before = Create(50) with
        {
            Settings = [new SnapshotSetting("PPT Limit [mW]", ["Precision Boost Overdrive"], BiosSettingKind.Number,
                125000, null, "Adjust total CPU socket power delivery capability.", "Limits", 1)],
            Sensors =
            [
                new("Processor", "Load", "CPU Total", "%", 4, 5, 6),
                new("Processor", "Temperature", "CPU Package", "°C", 40, 45, 50),
                new("Processor", "Power", "Package", "W", 60, 75, 90),
            ],
        };
        var after = before with { Settings = [before.Settings[0] with { Value = 150000 }] };
        before.Save(Path.Combine(_path, "before.json"));
        after.Save(Path.Combine(_path, "after.json"));
        await using var session = await Session.Start(CreateTools((_, _, _) => before));

        var found = await session.Call("find_settings", new() { ["snapshot"] = "before", ["text"] = "PPT" });
        var compared = await session.Call("compare_snapshots", new() { ["before"] = "before", ["after"] = "after", ["text"] = "PPT" });

        using var result = JsonDocument.Parse(found);
        var row = result.RootElement.GetProperty("settings")[0];
        Assert.Equal("125 W", row.GetProperty("configured").GetProperty("display").GetString());
        Assert.True(row.TryGetProperty("relatedMeasurement", out var reading));
        Assert.Equal(75, reading.GetProperty("average").GetDouble());
        Assert.Equal("Power", reading.GetProperty("type").GetString());
        using var comparison = JsonDocument.Parse(compared);
        var changed = comparison.RootElement.GetProperty("settings")[0];
        Assert.Equal("125 W", changed.GetProperty("configuredBefore").GetProperty("display").GetString());
        Assert.Equal("150 W", changed.GetProperty("configuredAfter").GetProperty("display").GetString());
        Assert.False(comparison.RootElement.TryGetProperty("intelRapl", out _));
        var pair = changed.GetProperty("relatedMeasurement");
        Assert.Equal(75, pair.GetProperty("before").GetDouble());
        Assert.Equal(75, pair.GetProperty("after").GetDouble());
        Assert.Equal(0, comparison.RootElement.GetProperty("totalSensors").GetInt32());
        foreach (var tool in await session.Client.ListToolsAsync())
        {
            if (tool.Name is not ("find_settings" or "compare_snapshots"))
                continue;
            var schema = Assert.NotNull(tool.ProtocolTool.OutputSchema);
            AssertFollows(schema, schema, tool.Name == "find_settings" ? result.RootElement : comparison.RootElement, tool.Name);
        }
    }

    [Fact]
    public async Task Reports_configured_units_without_changing_the_saved_value_or_guessing_from_names()
    {
        var snapshot = Create(50);
        var setting = Assert.Single(snapshot.Settings!);
        var documented = setting with { Help = "AC Loadline defined in 1/100 mOhms.", Offset = 4 };
        var source = snapshot with { Settings = [setting, documented] };
        source.Save(Path.Combine(_path, "one.json"));
        await using var session = await Session.Start(CreateTools((_, _, _) => source));

        var result = await session.Call("find_settings", new() { ["snapshot"] = "one", ["text"] = "loadline" });

        Assert.Contains("\"value\":50", result);
        using var json = JsonDocument.Parse(result);
        var rows = json.RootElement.GetProperty("settings");
        Assert.Equal(2, json.RootElement.GetProperty("total").GetInt32());
        Assert.False(rows[0].TryGetProperty("configured", out _));
        Assert.Equal("0.50 mΩ", rows[1].GetProperty("configured").GetProperty("display").GetString());
        var schema = Assert.NotNull((await session.Client.ListToolsAsync()).Single(t => t.Name == "find_settings").ProtocolTool.OutputSchema);
        AssertFollows(schema, schema, json.RootElement, "find_settings");
        Assert.Contains("1/100 mOhms", result);
        Assert.DoesNotContain("\"help\":", result);
    }

    [Fact]
    public void Missing_help_in_an_old_file_keeps_the_raw_number()
    {
        File.WriteAllText(Path.Combine(_path, "old.json"), """
            {"formatVersion":1,"board":{"model":"X"},"settings":[
              {"name":"AC Loadline","path":[],"kind":"number","value":50,"variable":"Cpu","offset":4}]}
            """);
        var tools = CreateTools((_, _, _) => Create(50));

        var found = Assert.Single(tools.FindSettings("old", "loadline").Settings);

        Assert.Equal(50, found.Value);
        Assert.Null(found.Configured);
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
            new([.. Enumerable.Range(0, 60).Select(i => new BiosSettingValue(
                new BiosSetting($"Setting {i}", "", ["Menu"], BiosSettingKind.Number,
                    new BiosSettingLocation("CpuSetup", Guid.Empty, 120, i * 2, 2, false), []), value, null))], []));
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
    public void Reports_default_changes_separately_from_configured_values()
    {
        var before = Create(50);
        var setting = Assert.Single(before.Settings!);
        (before with { Settings = [setting with { Default = new(80, null), ManufacturingDefault = new(90, null) }] })
            .Save(Path.Combine(_path, "one.json"));
        (before with
        {
            Board = before.Board with { BiosVersion = "2" },
            Settings = [setting with { Default = new(110, null), ManufacturingDefault = new(90, null) }]
        }).Save(Path.Combine(_path, "two.json"));
        var tools = CreateTools((_, _, _) => Create(50));

        var found = Assert.Single(tools.FindSettings("one", "loadline").Settings);
        var changed = Assert.Single(tools.CompareSnapshots("one", "two").Settings!);

        Assert.Equal(80m, found.Default!.Value);
        Assert.Equal(90m, found.ManufacturingDefault!.Value);
        Assert.Equal(("50", "50"), (changed.Before, changed.After));
        Assert.Equal(new DefaultChange(new(80, null), new(110, null)), changed.Default);
        Assert.Null(changed.ManufacturingDefault);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    public async Task Every_answer_follows_its_output_schema(string version)
    {
        File.WriteAllBytes(Path.Combine(_path, "one.rom"), TestImage.Create());
        var first = Create(50);
        var second = Create(80);
        (first with { Settings = [Assert.Single(first.Settings!) with { Default = new(80, null) }], Warnings = ["No driver."] })
            .Save(Path.Combine(_path, "one.json"));
        (second with
        {
            Board = second.Board with { BiosVersion = version },
            Settings = [Assert.Single(second.Settings!) with { Default = new(110, null) }]
        }).Save(Path.Combine(_path, "two.json"));
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));
        var tools = await session.Client.ListToolsAsync();
        var calls = new Dictionary<string, Dictionary<string, object?>>
        {
            ["list_snapshots"] = [],
            ["take_snapshot"] = new() { ["name"] = "three" },
            ["find_settings"] = new() { ["snapshot"] = "one", ["text"] = "loadline", ["includeHelp"] = true },
            ["read_sensors"] = new() { ["snapshot"] = "one" },
            ["compare_snapshots"] = new() { ["before"] = "one", ["after"] = "two" },
            ["compare_bios_images"] = new() { ["before"] = "one.rom", ["after"] = "one.rom" },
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
        Snapshot.Create(board, seconds: 1, sensors: new(sensors, [])).Save(Path.Combine(_path, "one.json"));
        Snapshot.Create(board, seconds: 1, sensors: new([.. sensors.Select(s => s with { Average = 2 })], []))
            .Save(Path.Combine(_path, "two.json"));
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

        Assert.Throws<ArgumentException>(() => folder.Load(name));
        Assert.Throws<ArgumentException>(() => folder.GetNewFile(name));
    }

    [Fact]
    public async Task Existing_snapshot_is_not_replaced()
    {
        var taken = 0;
        var tools = CreateTools((_, _, _) => { taken++; return Create(50); });
        await tools.TakeSnapshot("one", 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.TakeSnapshot("one", 1));
        Assert.Equal(1, taken);
    }

    [Fact]
    public async Task Unknown_snapshot_or_wrong_name_is_explained_to_the_client()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        Assert.Equal("An error occurred invoking 'read_sensors': There is no snapshot \"two\". Call list_snapshots to see the names.",
            await Refuse("two"));
        Assert.Equal("An error occurred invoking 'read_sensors': A snapshot name can hold only letters, digits, hyphens and underscores, up to 64.",
            await Refuse("../two"));

        async Task<string> Refuse(string name)
        {
            var result = await session.Client.CallToolAsync("read_sensors", new Dictionary<string, object?> { ["snapshot"] = name });
            Assert.True(result.IsError);
            return Assert.IsType<TextContentBlock>(result.Content[0]).Text;
        }
    }

    [Fact]
    public async Task Another_server_is_refused_at_once_while_a_measurement_runs()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finish = new ManualResetEventSlim();
        int asked = 0, searched = 0;
        var first = CreateTools((_, _, cancellationToken) =>
        {
            started.SetResult();
            finish.Wait(TimeSpan.FromSeconds(30), cancellationToken);
            return Create(50);
        });
        await using var second = await Session.Start(CreateTools(
            (_, _, _) => { asked++; return Create(50); }, () => { searched++; return new FoundImage(null, null); }));
        var arguments = new Dictionary<string, object?> { ["name"] = "two", ["seconds"] = 1 };

        var running = first.TakeSnapshot("one", 1);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var refused = await second.Client.CallToolAsync("take_snapshot", arguments);
        var (askedWhileRunning, searchedWhileRunning) = (asked, searched);
        finish.Set();
        await running;

        Assert.True(refused.IsError);
        Assert.Contains("Another Probe measurement is running", Assert.IsType<TextContentBlock>(refused.Content[0]).Text);
        Assert.Equal(0, askedWhileRunning);
        Assert.Equal(0, searchedWhileRunning);
        await second.Call("take_snapshot", arguments);
        Assert.Equal(1, asked);
        Assert.Equal(1, searched);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Measurement_of_a_process_with_more_rights_is_noticed()
    {
        using var other = MutexAcl.Create(false, _lock, out _, new MutexSecurity());

        Assert.Throws<InvalidOperationException>(() => Measurement.Start(_lock));
    }

    [Fact]
    public async Task Real_duration_and_sample_count_reach_the_client()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50) with { Timing = new(1.25, 1) }));

        using var taken = JsonDocument.Parse(await session.Call("take_snapshot", new() { ["name"] = "one", ["seconds"] = 1 }));
        using var read = JsonDocument.Parse(await session.Call("read_sensors", new() { ["snapshot"] = "one" }));

        Assert.All([taken, read], json =>
        {
            var timing = json.RootElement.GetProperty("timing");
            Assert.Equal(1.25, timing.GetProperty("elapsedSeconds").GetDouble());
            Assert.Equal(1, timing.GetProperty("samples").GetInt32());
        });
    }

    [Fact]
    public void List_skips_other_files()
    {
        File.WriteAllText(Path.Combine(_path, "package.json"), "{}");
        Create(50).Save(Path.Combine(_path, "one.json"));

        Assert.Equal("one", Assert.Single(CreateTools((_, _, _) => Create(50)).ListSnapshots().Snapshots).Name);
    }

    private static BoardInfo Installed(string version, string date) => new("MSI", "Board", version, date);

    private ProbeTools CreateTools(Func<int, Action<int>, CancellationToken, Snapshot> take, Func<FoundImage>? findImage = null) => new(
        new SnapshotFolder(_path), new BiosFolder(_path, false),
        (_, seconds, onSecond, cancellationToken) => Task.Run(() => take(seconds, onSecond, cancellationToken), cancellationToken),
        () => new PcInfo([new MemoryModule("A2", 32, "DDR5", "A-DATA", "AX5U", null, 6400, null)],
            [new PcieDevice("Graphics", "Test GPU", 4, 16, 4, 16, "32.0.32031.5009", new DateOnly(2026, 12, 13))], []),
        findImage ?? (() => new FoundImage(null, null)),
        image => McpCommand.GetSnapshotCommand("rigprobe.exe", image, false), () => Measurement.Start(_lock));

    [Fact]
    public async Task Read_hardware_carries_the_driver_version_and_date()
    {
        await using var session = await Session.Start(CreateTools((_, _, _) => Create(50)));

        var result = await session.Client.CallToolAsync("read_hardware", new Dictionary<string, object?>());
        var json = Assert.IsType<JsonElement>(result.StructuredContent).GetRawText();

        Assert.Contains("\"driverVersion\":\"32.0.32031.5009\"", json);
        Assert.Contains("\"driverDate\":\"2026-12-13\"", json);
    }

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
            var allowed = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()).ToArray() : [type.GetString()];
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
            new BoardInfo("MSI", "Board", "1", "01/01/2026"), new([new BiosSettingValue(setting, loadline, null)], []), 1,
            new([new SensorSummary("CPU", "Load", "CPU Total", "%", 1, 1, 1)], []));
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
