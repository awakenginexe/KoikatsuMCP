using System.Text.Json;
using System.Text.Json.Nodes;
using KoikatuMakerMCP.Core;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests.Bones;

/// <summary>The five bone/history/checkpoint tools through a real MCP client and server process, with echoing plugin commands.</summary>
public sealed class BoneToolsMcpTests : IDisposable
{
    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-bone-" + Guid.NewGuid().ToString("N"));
    private FakePlugin? plugin;

    public void Dispose()
    {
        plugin?.Dispose();
        try { Directory.Delete(gameDir, true); } catch { }
    }

    private static readonly string[] Commands =
    {
        "bone.list", "bone.get", "bone.set", "bone.reset", "history.list", "history.undo",
        "checkpoint.create", "checkpoint.list", "checkpoint.restore", "checkpoint.delete"
    };

    private async Task<McpClient> StartAsync()
    {
        Directory.CreateDirectory(gameDir);
        plugin = new FakePlugin(gameDir, "tok", reg =>
        {
            foreach (string c in Commands)
            {
                string cmd = c;
                reg.Register(cmd, cmd, "{}", false, ctx =>
                {
                    // a reset of the bone "missing" stands in for any plugin-side failure
                    if (cmd == "bone.reset" && ctx.Args.TryGetValue("names", out var n) && n is List<object> l && l.Contains("missing"))
                        throw new CommandException(ErrorCodes.NotFound, "no such bone", "ask bone_list");
                    return new Dictionary<string, object> { ["cmd"] = cmd, ["args"] = ctx.Args };
                });
            }
        });
        return await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-bone-test",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = gameDir, ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs") }
        }));
    }

    private static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private static async Task<JsonNode> Ok(McpClient c, string tool, Dictionary<string, object?> args)
    {
        var res = await c.CallToolAsync(tool, args);
        Assert.NotEqual(true, res.IsError);
        return JsonNode.Parse(Text(res))!;
    }

    private static async Task<JsonNode> Err(McpClient c, string tool, Dictionary<string, object?> args)
    {
        var res = await c.CallToolAsync(tool, args);
        Assert.Equal(true, res.IsError);
        return JsonNode.Parse(Text(res))!;
    }

    [Fact]
    public async Task ExactlyTheFiveToolsAreListedWithDescribedParameters()
    {
        await using var client = await StartAsync();
        var tools = (await client.ListToolsAsync()).Where(t => new[] { "bone_list", "bone_get", "bone_set", "undo", "checkpoint" }.Contains(t.Name)).ToList();
        Assert.Equal(5, tools.Count);
        foreach (var t in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
            foreach (var prop in t.JsonSchema.GetProperty("properties").EnumerateObject())
                Assert.True(prop.Value.TryGetProperty("description", out var d) && d.GetString()!.Length > 5, t.Name + "." + prop.Name + " has no description");
        }
        Assert.Contains("try", tools.Single(t => t.Name == "bone_set").Description!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BoneListMapsQueryGroupPagingAndClampsLimit()
    {
        await using var client = await StartAsync();
        var r = await Ok(client, "bone_list", new() { ["query"] = "thigh", ["group"] = "leg", ["onlyModified"] = true, ["limit"] = 9999, ["offset"] = 5 });
        Assert.Equal("bone.list", (string)r["cmd"]!);
        var a = r["args"]!;
        Assert.Equal("thigh", (string)a["query"]!);
        Assert.Equal("leg", (string)a["group"]!);
        Assert.True((bool)a["only_modified"]!);
        Assert.Equal(100, (int)a["limit"]!);
        Assert.Equal(5, (int)a["offset"]!);
    }

    [Fact]
    public async Task BoneGetMapsNamesAndTurnsNumericOutfitIntoANumber()
    {
        await using var client = await StartAsync();
        var a = (await Ok(client, "bone_get", new() { ["names"] = new[] { "cf_n_height" }, ["coordinate"] = "3" }))["args"]!;
        Assert.Equal("cf_n_height", (string)a["names"]![0]!);
        Assert.Equal(JsonValueKind.Number, a["coordinate"]!.GetValueKind());
        Assert.Equal(3, (int)a["coordinate"]!);
        var b = (await Ok(client, "bone_get", new() { ["coordinate"] = "Gym" }))["args"]!;
        Assert.Equal("Gym", (string)b["coordinate"]!);
    }

    [Fact]
    public async Task BoneSetForwardsTheBoneMapUnchangedWithFlags()
    {
        await using var client = await StartAsync();
        var bones = new JsonObject { ["cf_s_thigh01_LR"] = new JsonObject { ["scale"] = new JsonArray(1.1, 1, 1.1) }, ["cf_n_height"] = new JsonObject { ["scale"] = 0.97 } };
        var r = await Ok(client, "bone_set", new() { ["bones"] = bones, ["relative"] = true, ["coordinate"] = "current" });
        Assert.Equal("bone.set", (string)r["cmd"]!);
        var a = r["args"]!;
        Assert.True((bool)a["relative"]!);
        Assert.Equal("current", (string)a["coordinate"]!);
        Assert.Equal(1.1, (double)a["bones"]!["cf_s_thigh01_LR"]!["scale"]![0]!, 6);
        Assert.Equal(0.97, (double)a["bones"]!["cf_n_height"]!["scale"]!, 6);
    }

    [Fact]
    public async Task BoneSetResetModesMapToBoneReset()
    {
        await using var client = await StartAsync();
        var all = await Ok(client, "bone_set", new() { ["resetAll"] = true });
        Assert.Equal("bone.reset", (string)all["cmd"]!);
        Assert.True((bool)all["args"]!["all"]!);
        Assert.Equal("leg", (string)(await Ok(client, "bone_set", new() { ["resetGroup"] = "leg" }))["args"]!["group"]!);
        Assert.Equal("cf_n_height", (string)(await Ok(client, "bone_set", new() { ["resetNames"] = new[] { "cf_n_height" } }))["args"]!["names"]![0]!);
    }

    [Fact]
    public async Task PluginErrorsComeBackAsStructuredToolErrors()
    {
        await using var client = await StartAsync();
        var e = await Err(client, "bone_set", new() { ["resetNames"] = new[] { "missing" } });
        Assert.Equal("NOT_FOUND", (string)e["error"]!);
        Assert.Equal("ask bone_list", (string)e["hint"]!);
    }

    [Fact]
    public async Task BoneSetNeedsExactlyOneKindOfWork()
    {
        await using var client = await StartAsync();
        var e = await Err(client, "bone_set", new());
        Assert.Equal("BAD_ARGS", (string)e["error"]!);
        var both = await Err(client, "bone_set", new() { ["bones"] = new JsonObject { ["cf_n_height"] = new JsonObject { ["scale"] = 1.0 } }, ["resetAll"] = true });
        Assert.Equal("BAD_ARGS", (string)both["error"]!);
        var two = await Err(client, "bone_set", new() { ["resetAll"] = true, ["resetGroup"] = "leg" });
        Assert.Equal("BAD_ARGS", (string)two["error"]!);
    }

    [Fact]
    public async Task UndoMapsListAndUndoAndRejectsBadInput()
    {
        await using var client = await StartAsync();
        Assert.Equal("history.list", (string)(await Ok(client, "undo", new()))["cmd"]!);
        var u = await Ok(client, "undo", new() { ["action"] = "undo", ["steps"] = 3 });
        Assert.Equal("history.undo", (string)u["cmd"]!);
        Assert.Equal(3, (int)u["args"]!["steps"]!);
        Assert.Equal("BAD_ARGS", (string)(await Err(client, "undo", new() { ["action"] = "undo", ["steps"] = 0 }))["error"]!);
        Assert.Equal("BAD_ARGS", (string)(await Err(client, "undo", new() { ["action"] = "redo" }))["error"]!);
    }

    [Fact]
    public async Task CheckpointMapsEveryActionAndValidatesSelectors()
    {
        await using var client = await StartAsync();
        var c = await Ok(client, "checkpoint", new() { ["action"] = "create", ["name"] = "base", ["note"] = "start" });
        Assert.Equal("checkpoint.create", (string)c["cmd"]!);
        Assert.Equal("base", (string)c["args"]!["name"]!);
        Assert.Equal("start", (string)c["args"]!["note"]!);
        Assert.Equal("checkpoint.list", (string)(await Ok(client, "checkpoint", new() { ["action"] = "list" }))["cmd"]!);
        Assert.Equal("CONFLICT", (string)(await Err(client, "checkpoint", new() { ["action"] = "restore", ["id"] = 4 }))["error"]!);
        var r = await Ok(client, "checkpoint", new() { ["action"] = "restore", ["id"] = 4, ["discard_unsaved"] = true });
        Assert.Equal("checkpoint.restore", (string)r["cmd"]!);
        Assert.Equal(4, (int)r["args"]!["id"]!);
        var d = await Ok(client, "checkpoint", new() { ["action"] = "delete", ["name"] = "base" });
        Assert.Equal("checkpoint.delete", (string)d["cmd"]!);
        Assert.Equal("BAD_ARGS", (string)(await Err(client, "checkpoint", new() { ["action"] = "restore" }))["error"]!);
        Assert.Equal("BAD_ARGS", (string)(await Err(client, "checkpoint", new() { ["action"] = "delete", ["name"] = "a", ["id"] = 1 }))["error"]!);
        Assert.Equal("BAD_ARGS", (string)(await Err(client, "checkpoint", new() { ["action"] = "wipe" }))["error"]!);
    }
}
