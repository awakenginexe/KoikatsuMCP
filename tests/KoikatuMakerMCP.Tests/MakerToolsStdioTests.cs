using System.Text.Json.Nodes;
using KoikatuMakerMCP.Core;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests;

/// <summary>The core Maker tools through the real MCP client and server process; the plugin side is a fake that echoes command and arguments.</summary>
public sealed class MakerToolsStdioTests : IDisposable
{
    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-maker-" + Guid.NewGuid().ToString("N"));
    private FakePlugin? plugin;

    public void Dispose()
    {
        plugin?.Dispose();
        try { Directory.Delete(gameDir, true); } catch { }
    }

    private async Task<McpClient> StartAsync()
    {
        Directory.CreateDirectory(gameDir);
        plugin = new FakePlugin(gameDir, "tok", reg =>
        {
            foreach (string cmd in new[] { "maker.enter", "maker.exit", "card.load", "card.save", "camera.get", "camera.set", "capture.shot", "chara.shape" })
                reg.Register(cmd, cmd, "{}", false, ctx => new Dictionary<string, object> { ["cmd"] = ctx.Command, ["args"] = ctx.Args });
        });
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-maker",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = gameDir, ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs") }
        });
        return await McpClient.CreateAsync(transport);
    }

    private static JsonNode Echo(CallToolResult r)
    {
        Assert.NotEqual(true, r.IsError);
        return JsonNode.Parse(string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text)))!;
    }

    [Fact]
    public async Task Lists_the_maker_tools_with_descriptions()
    {
        await using var client = await StartAsync();
        var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);
        foreach (string n in new[] { "maker_open", "maker_close", "card_load", "card_save", "camera", "capture", "shape_raw" })
        {
            Assert.True(tools.ContainsKey(n), n);
            Assert.True(tools[n].Description!.Length > 60, n);
        }
    }

    [Fact]
    public async Task Maker_open_passes_the_sex_and_card_tools_pass_path_and_overwrite()
    {
        await using var client = await StartAsync();
        var open = Echo(await client.CallToolAsync("maker_open", new Dictionary<string, object?> { ["sex"] = "male" }));
        Assert.Equal("maker.enter", (string?)open["cmd"]);
        Assert.Equal("male", (string?)open["args"]!["sex"]);

        Assert.True((await client.CallToolAsync("card_load", new Dictionary<string, object?> { ["path"] = "cards/a.png" })).IsError);
        Assert.True((await client.CallToolAsync("maker_close", new Dictionary<string, object?>())).IsError);
        var load = Echo(await client.CallToolAsync("card_load", new Dictionary<string, object?> { ["path"] = "cards/a.png", ["discard_unsaved"] = true }));
        Assert.Equal("cards/a.png", (string?)load["args"]!["path"]);

        var save = Echo(await client.CallToolAsync("card_save", new Dictionary<string, object?> { ["path"] = "cards/b.png", ["overwrite"] = true }));
        Assert.Equal(true, (bool?)save["args"]!["overwrite"]);

        var save2 = Echo(await client.CallToolAsync("card_save", new Dictionary<string, object?> { ["path"] = "cards/c.png" }));
        Assert.Null(save2["args"]!["overwrite"]);
    }

    [Fact]
    public async Task Camera_without_args_reads_and_with_args_sets()
    {
        await using var client = await StartAsync();
        var get = Echo(await client.CallToolAsync("camera", new Dictionary<string, object?>()));
        Assert.Equal("camera.get", (string?)get["cmd"]);

        var set = Echo(await client.CallToolAsync("camera", new Dictionary<string, object?> { ["view"] = "left", ["focus"] = "face", ["zoom"] = 1.5 }));
        Assert.Equal("camera.set", (string?)set["cmd"]);
        Assert.Equal("left", (string?)set["args"]!["view"]);
        Assert.Equal("face", (string?)set["args"]!["focus"]);
        Assert.Equal(1.5, (double?)set["args"]!["zoom"]);
    }

    [Fact]
    public async Task Capture_forwards_views_as_given_and_omits_unset_options()
    {
        await using var client = await StartAsync();
        var views = new object[] { "front", "left:face", new Dictionary<string, object?> { ["yaw"] = 20, ["focus"] = "head" } };
        var res = Echo(await client.CallToolAsync("capture", new Dictionary<string, object?> { ["views"] = views, ["layout"] = "grid", ["width"] = 384 }));
        var args = res["args"]!;
        Assert.Equal("capture.shot", (string?)res["cmd"]);
        Assert.Equal(3, args["views"]!.AsArray().Count);
        Assert.Equal("front", (string?)args["views"]![0]);
        Assert.Equal(20, (int?)args["views"]![2]!["yaw"]);
        Assert.Equal("grid", (string?)args["layout"]);
        Assert.Equal(384, (int?)args["width"]);
        Assert.Null(args["height"]);
        Assert.Null(args["look"]);
    }

    [Fact]
    public async Task Shape_raw_sends_part_and_optional_set()
    {
        await using var client = await StartAsync();
        var read = Echo(await client.CallToolAsync("shape_raw", new Dictionary<string, object?> { ["part"] = "face" }));
        Assert.Equal("face", (string?)read["args"]!["part"]);
        Assert.Null(read["args"]!["set"]);

        var write = Echo(await client.CallToolAsync("shape_raw", new Dictionary<string, object?> { ["part"] = "body", ["set"] = new Dictionary<string, object?> { ["0"] = 0.9 } }));
        Assert.Equal(0.9, (double?)write["args"]!["set"]!["0"]);
    }
}
