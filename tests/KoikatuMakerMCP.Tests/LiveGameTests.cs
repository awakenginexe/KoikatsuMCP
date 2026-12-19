using System.Diagnostics;
using System.Text.Json.Nodes;
using KoikatuMakerMCP.Client;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests;

public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute(string flag)
    {
        if (Environment.GetEnvironmentVariable(flag) != "1") Skip = $"Requires {flag}=1 and a disposable game.";
    }
}

/// <summary>
/// End-to-end through the real MCP server process against the RUNNING game (Chara Maker already open with a disposable character).
/// Skipped unless env KKMCP_LIVE=1. Run by tools/rt_run.ps1 -KeepGame, never in normal `dotnet test`.
/// </summary>
public sealed class LiveGameTests
{
    private static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    [LiveFact("KKMCP_LIVE")]
    public async Task Real_server_drives_the_real_game()
    {
        string game = Endpoint.ResolveGameDir(null) ?? throw new InvalidOperationException("Set KOIKATU_DIR for the live test.");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-live",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = game }
        });
        await using var client = await McpClient.CreateAsync(transport);

        var tools = (await client.ListToolsAsync()).Select(t => t.Name).ToHashSet();
        foreach (string n in new[] { "maker_status", "capture", "chara_set", "card_save", "asset_search", "bone_get", "texture_targets" })
            Assert.Contains(n, tools);

        var status = await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
        Assert.NotEqual(true, status.IsError);
        var active = JsonNode.Parse(Text(status))!;
        Assert.Equal(int.Parse(Environment.GetEnvironmentVariable("KKMCP_GAME_PID")!), (int)active["game"]!["pid"]!);
        Assert.True((bool)active["makerReady"]!);
        Assert.NotNull(active["active"]!["characterId"]);
        Assert.InRange((int)active["active"]!["coordinate"]!, 0, 6);

        var shot = await client.CallToolAsync("capture", new Dictionary<string, object?> { ["views"] = new object[] { "front:face" }, ["width"] = 256, ["height"] = 256 });
        Assert.NotEqual(true, shot.IsError);
        var img = Assert.Single(shot.Content.OfType<ImageContentBlock>());
        Assert.True(img.DecodedData.Length > 2000, "image bytes");

        var set = await client.CallToolAsync("chara_set", new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["face.eye.height"] = 0.7 } });
        Assert.NotEqual(true, set.IsError);
        var get = await client.CallToolAsync("chara_get", new Dictionary<string, object?> { ["keys"] = new[] { "face.eye.height" } });
        Assert.Contains("0.7", Text(get));
        var undo = await client.CallToolAsync("undo", new Dictionary<string, object?> { ["action"] = "undo" });
        Assert.NotEqual(true, undo.IsError);

        string card = "regression/v030/live/mcp_e2e_" + Guid.NewGuid().ToString("N")[..6] + ".png";
        var save = await client.CallToolAsync("card_save", new Dictionary<string, object?> { ["path"] = card });
        Assert.NotEqual(true, save.IsError);
        var again = await client.CallToolAsync("card_save", new Dictionary<string, object?> { ["path"] = card });
        Assert.Equal(true, again.IsError);
        Assert.Contains("ALREADY_EXISTS", Text(again));

        var bad = await client.CallToolAsync("card_load", new Dictionary<string, object?> { ["path"] = @"..\..\Windows\win.ini", ["discard_unsaved"] = true });
        Assert.Equal(true, bad.IsError);
        Assert.Contains("FORBIDDEN_PATH", Text(bad));

        // Hints written by the plugin name dotted commands (texture.targets); the server must show real tool names.
        var hint = await client.CallToolAsync("texture_import", new Dictionary<string, object?> { ["action"] = "import", ["target"] = "acc:99", ["file"] = "imports/none.png" });
        Assert.Equal(true, hint.IsError);
        Assert.DoesNotContain("texture.targets", Text(hint));
        Assert.Contains("texture_targets", Text(hint));

        // A native slider event between the read and write must survive an unrelated edit and undo.
        using var ui = new PluginConnection(new PluginConnectionOptions { GameDir = game });
        var live = await ui.CallAsync("sys.info");
        Assert.Equal((int)active["game"]!["pid"]!, (int)live!["game"]!["pid"]!);
        const string width = "face.head.width", height = "face.eye.height";
        var keys = new Dictionary<string, object?> { ["keys"] = new[] { width, height } };
        async Task<double> Read(string key) => (double)JsonNode.Parse(Text(await client.CallToolAsync("chara_get", keys)))!["values"]![key]!;
        Task<CallToolResult> Write(string key, double value) => client.CallToolAsync("chara_set",
            new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { [key] = value } }).AsTask();
        double original = await Read(width), other = await Read(height);
        double manual = original < .5 ? .69 : .31;
        var moved = await ui.CallAsync("probe.ui", new JsonObject {
            ["touch"] = new JsonObject { ["part"] = "face", ["index"] = 0, ["value"] = manual }
        });
        Assert.Equal(manual, (double)moved!["touch"]!["card_value"]!, 3);
        Assert.NotEqual(true, (await Write(height, other < .5 ? .72 : .28)).IsError);
        Assert.Contains("CONFLICT", Text(await Write(width, .48)));
        var reverted = await client.CallToolAsync("undo", new Dictionary<string, object?> { ["action"] = "undo" });
        Assert.NotEqual(true, reverted.IsError);
        Assert.Equal(other, await Read(height), 3);
        Assert.Contains("CONFLICT", Text(await Write(width, .48)));
        await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
        Assert.Equal(manual, await Read(width), 3);
        var panels = await ui.CallAsync("probe.ui");
        Assert.Equal(0, (int)panels!["before_refresh"]!["stale"]!);
    }

    /// <summary>
    /// Kills the game process in env KKMCP_GAME_PID mid-session, expects a clear GAME_NOT_RUNNING error, relaunches the game itself,
    /// expects the SAME MCP session to reconnect, then opens and closes Chara Maker through the tools. Env KKMCP_LIVE_RESTART=1.
    /// The new PID is written to env KKMCP_PID_FILE so the caller can stop it.
    /// </summary>
    [LiveFact("KKMCP_LIVE_RESTART")]
    public async Task Session_survives_a_game_restart_and_drives_maker_open_close()
    {
        string game = Endpoint.ResolveGameDir(null) ?? throw new InvalidOperationException("Set KOIKATU_DIR for the live test.");
        int oldPid = int.Parse(Environment.GetEnvironmentVariable("KKMCP_GAME_PID")!);
        string pidFile = Environment.GetEnvironmentVariable("KKMCP_PID_FILE")!;
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-live-restart",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = game }
        });
        await using var client = await McpClient.CreateAsync(transport);
        var before = await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
        Assert.NotEqual(true, before.IsError);

        var status = JsonNode.Parse(Text(before))!;
        Assert.Equal(oldPid, (int)status["game"]!["pid"]!);
        Assert.False((bool)status["makerReady"]!);
        using (var old = Process.GetProcessById(oldPid))
        {
            Assert.Equal(Path.GetFullPath(Path.Combine(game, "Koikatu.exe")), old.MainModule!.FileName, ignoreCase: true);
            old.Kill();
            Assert.True(old.WaitForExit(30000));
        }
        var down = await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
        Assert.Equal(true, down.IsError);
        Assert.Contains("GAME_NOT_RUNNING", Text(down));

        var psi = new ProcessStartInfo(Path.Combine(game, "Koikatu.exe")) { WorkingDirectory = game, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        using var fresh = Process.Start(psi)!;
        File.WriteAllText(pidFile, fresh.Id.ToString());
        bool up = false;
        for (int i = 0; i < 60 && !up; i++)
        {
            await Task.Delay(3000);
            var s = await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
            up = s.IsError != true && (int)JsonNode.Parse(Text(s))!["game"]!["pid"]! == fresh.Id;
        }
        Assert.True(up, "same session did not reconnect within 180 s");

        var open = await client.CallToolAsync("maker_open", new Dictionary<string, object?> { ["sex"] = "female" });
        Assert.NotEqual(true, open.IsError);
        if (Environment.GetEnvironmentVariable("KKMCP_HAIR_CARD") is { Length: > 0 } card)
        {
            var load = await client.CallToolAsync("card_load", new Dictionary<string, object?> { ["path"] = card, ["discard_unsaved"] = true });
            Assert.NotEqual(true, load.IsError);
            var part = await client.CallToolAsync("hair_transform", new Dictionary<string, object?> { ["target"] = "hair_front" });
            Assert.NotEqual(true, part.IsError);
            var live = JsonNode.Parse(Text(part))!;
            Assert.True((bool)live["applied"]!, Text(part));
            Assert.Equal(2, (double)live["pos"]![0]!);
            Assert.Equal(5, (double)live["rot"]![2]!);
            Assert.Equal(1.05, (double)live["scl"]![0]!, 3);
        }
        var shot = await client.CallToolAsync("capture", new Dictionary<string, object?> { ["views"] = new object[] { "front" }, ["width"] = 256, ["height"] = 341 });
        Assert.NotEqual(true, shot.IsError);
        Assert.Single(shot.Content.OfType<ImageContentBlock>());
        var close = await client.CallToolAsync("maker_close", new Dictionary<string, object?> { ["discard_unsaved"] = true });
        Assert.NotEqual(true, close.IsError);
        var after = await client.CallToolAsync("capture", new Dictionary<string, object?>());
        Assert.Equal(true, after.IsError);
        Assert.Contains("NOT_IN_MAKER", Text(after));
    }
}
