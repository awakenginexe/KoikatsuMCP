using System.Text.Json.Nodes;
using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Server.Tools;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests.Params;

/// <summary>The four parameter tools through the real MCP client and server process; the plugin side is a fake that echoes arguments.</summary>
public sealed class ParamToolsStdioTests : IDisposable
{
    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-params-" + Guid.NewGuid().ToString("N"));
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
            foreach (string cmd in new[] { "chara.get", "chara.set", "chara.reset" })
                reg.Register(cmd, cmd, "{}", false, ctx => new Dictionary<string, object> { ["cmd"] = ctx.Command, ["args"] = ctx.Args });
        });
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-params",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = gameDir, ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs") }
        });
        return await McpClient.CreateAsync(transport);
    }

    private static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    [Fact]
    public async Task Lists_the_four_parameter_tools_with_descriptions()
    {
        await using var client = await StartAsync();
        var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);
        foreach (string n in new[] { "param_list", "chara_get", "chara_set", "chara_reset" })
        {
            Assert.True(tools.ContainsKey(n), n);
            Assert.True(tools[n].Description!.Length > 80, n);
        }
    }

    [Fact]
    public async Task Param_list_without_args_summarises_groups_without_a_plugin_call()
    {
        await using var client = await StartAsync();
        plugin!.Dispose();
        var res = await client.CallToolAsync("param_list", new Dictionary<string, object?>());
        Assert.NotEqual(true, res.IsError);
        string text = Text(res);
        Assert.Contains("face.eye |", text);
        Assert.Contains("body.tattoo |", text);
        Assert.Contains("Total ", text);
    }

    [Fact]
    public async Task Param_list_rows_filter_by_group_and_query_and_page()
    {
        await using var client = await StartAsync();
        string eye = Text(await client.CallToolAsync("param_list", new Dictionary<string, object?> { ["group"] = "face.eye", ["query"] = "eyelash" }));
        Assert.Contains("face.eye.eyeline_up_id | asset_id |", eye);
        Assert.DoesNotContain("body.", eye);

        string page1 = Text(await client.CallToolAsync("param_list", new Dictionary<string, object?> { ["group"] = "body", ["limit"] = 5 }));
        Assert.Contains("Showing 5 of", page1);
        Assert.Contains("Next: offset=5.", page1);
        string page2 = Text(await client.CallToolAsync("param_list", new Dictionary<string, object?> { ["group"] = "body", ["limit"] = 5, ["offset"] = 5 }));
        Assert.NotEqual(page1.Split('\n')[1], page2.Split('\n')[1]);
    }

    [Fact]
    public async Task Param_list_row_shows_range_default_and_unlocked_range()
    {
        await using var client = await StartAsync();
        string text = Text(await client.CallToolAsync("param_list", new Dictionary<string, object?> { ["query"] = "face.head.width" }));
        Assert.Contains("face.head.width | float | 0..1 (unlocked -1..2) | 0.5 |", text);
    }

    [Fact]
    public async Task Param_list_unknown_group_is_an_error_listing_groups()
    {
        await using var client = await StartAsync();
        var res = await client.CallToolAsync("param_list", new Dictionary<string, object?> { ["group"] = "nope" });
        Assert.Equal(true, res.IsError);
        Assert.Contains("face.eye", Text(res));
    }

    [Fact]
    public async Task Chara_set_forwards_values_and_dry_run()
    {
        await using var client = await StartAsync();
        var res = await client.CallToolAsync("chara_set", new Dictionary<string, object?>
        {
            ["values"] = new Dictionary<string, object?> { ["face.eye.width"] = 0.6, ["face.mouth.double_tooth"] = true, ["face.iris_l.color"] = "#3A7BD5" },
            ["dry_run"] = true
        });
        Assert.NotEqual(true, res.IsError);
        var json = JsonNode.Parse(Text(res))!;
        Assert.Equal("chara.set", (string)json["cmd"]!);
        Assert.Equal(0.6, (double)json["args"]!["values"]!["face.eye.width"]!);
        Assert.True((bool)json["args"]!["values"]!["face.mouth.double_tooth"]!);
        Assert.Equal("#3A7BD5", (string)json["args"]!["values"]!["face.iris_l.color"]!);
        Assert.True((bool)json["args"]!["dry_run"]!);
    }

    [Fact]
    public async Task Chara_get_and_reset_forward_keys_and_groups()
    {
        await using var client = await StartAsync();
        var get = JsonNode.Parse(Text(await client.CallToolAsync("chara_get", new Dictionary<string, object?> { ["keys"] = new[] { "face.eye.width" }, ["groups"] = new[] { "body.arm" } })))!;
        Assert.Equal("chara.get", (string)get["cmd"]!);
        Assert.Equal("face.eye.width", (string)get["args"]!["keys"]![0]!);
        Assert.Equal("body.arm", (string)get["args"]!["groups"]![0]!);

        var reset = JsonNode.Parse(Text(await client.CallToolAsync("chara_reset", new Dictionary<string, object?> { ["groups"] = new[] { "face" } })))!;
        Assert.Equal("chara.reset", (string)reset["cmd"]!);
        Assert.Null(reset["args"]!["keys"]);
    }

    [Fact]
    public async Task Plugin_errors_reach_the_model_as_structured_tool_errors()
    {
        Directory.CreateDirectory(gameDir);
        plugin = new FakePlugin(gameDir, "tok", reg => reg.Register("chara.set", "set", "{}", false,
            ctx => throw new CommandException(ErrorCodes.BadArgs, "face.head.width: 1.7 is outside 0..1.", "SliderUnlocker is not installed")));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-params-err", Command = "dotnet", Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = gameDir, ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs") }
        });
        await using var client = await McpClient.CreateAsync(transport);
        var res = await client.CallToolAsync("chara_set", new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["face.head.width"] = 1.7 } });
        Assert.Equal(true, res.IsError);
        var json = JsonNode.Parse(Text(res))!;
        Assert.Equal("BAD_ARGS", (string)json["error"]!);
        Assert.Contains("face.head.width", (string)json["message"]!);
        Assert.Contains("SliderUnlocker", (string)json["hint"]!);
    }

    [Fact]
    public void Catalog_covers_every_registry_row()
    {
        var cat = ParamCatalog.Load();
        Assert.Equal(KoikatuMakerMCP.Maker.ParamRegistry.Parse(RepoFiles.ParamsJson()).Params.Count, cat.Count);
    }
}
