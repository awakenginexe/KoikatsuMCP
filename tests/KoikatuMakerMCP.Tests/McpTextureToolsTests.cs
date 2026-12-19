using System.Text.Json.Nodes;
using KoikatuMakerMCP.Core;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests;

/// <summary>The texture/workspace MCP tools over real stdio, against a fake plugin that echoes the command and arguments it receives.</summary>
public sealed class McpTextureToolsTests : IDisposable
{
    private static readonly string[] Commands =
    {
        "texture.targets", "overlay.list", "texture.export", "uv.export", "texture.import", "texture.restore", "texture.undo",
        "material.list", "material.get", "material.set", "workspace.info", "task.create", "task.status"
    };

    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-tex-" + Guid.NewGuid().ToString("N"));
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
            foreach (string name in Commands)
            {
                string captured = name;
                reg.Register(captured, captured, "{}", false, ctx =>
                {
                    var props = ctx.Obj("properties");
                    if (props != null && props.ContainsKey("Boom")) throw new CommandException(ErrorCodes.Unsupported, "MaterialEditor is not installed.", "install it");
                    return new Dictionary<string, object> { ["cmd"] = captured, ["args"] = ctx.Args };
                });
            }
        });
        return await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-test", Command = "dotnet", Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = gameDir, ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs") }
        }));
    }

    private static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private async Task<(string cmd, JsonNode args)> Call(McpClient c, string tool, Dictionary<string, object?> args)
    {
        var res = await c.CallToolAsync(tool, args);
        Assert.NotEqual(true, res.IsError);
        var json = JsonNode.Parse(Text(res))!;
        return ((string)json["cmd"]!, json["args"]!);
    }

    [Fact]
    public async Task ListsSixTextureAndWorkspaceToolsWithRichDescriptions()
    {
        await using var c = await StartAsync();
        var tools = await c.ListToolsAsync();
        foreach (string n in new[] { "texture_targets", "texture_export", "texture_import", "material", "workspace_info", "paint_task" })
        {
            var t = tools.Single(x => x.Name == n);
            Assert.True(t.Description!.Length > 150, n);
        }
        Assert.Contains("asset_search", tools.Single(x => x.Name == "paint_task").Description);
        Assert.Contains("untrusted", tools.Single(x => x.Name == "texture_targets").Description);
    }

    [Fact]
    public async Task TextureTargetsMapsToTargetsOrOverlayList()
    {
        await using var c = await StartAsync();
        var (cmd, args) = await Call(c, "texture_targets", new() { ["target"] = "face" });
        Assert.Equal("texture.targets", cmd);
        Assert.Equal("face", (string)args["target"]!);
        var (cmd2, _) = await Call(c, "texture_targets", new() { ["overlays"] = true });
        Assert.Equal("overlay.list", cmd2);
    }

    [Fact]
    public async Task TextureExportRoutesByKind()
    {
        await using var c = await StartAsync();
        var (cmd, args) = await Call(c, "texture_export", new() { ["target"] = "clothes:top", ["kind"] = "current", ["texture"] = "MainTex" });
        Assert.Equal("texture.export", cmd);
        Assert.Equal("current", (string)args["kind"]!);
        var (cmd2, args2) = await Call(c, "texture_export", new() { ["target"] = "face", ["kind"] = "uv", ["size"] = 1024, ["split"] = true });
        Assert.Equal("uv.export", cmd2);
        Assert.Equal(1024, (int)args2["size"]!);
        Assert.True((bool)args2["split"]!);
        Assert.Null(args2["kind"]);
    }

    [Fact]
    public async Task BadKindIsAStructuredError()
    {
        await using var c = await StartAsync();
        var res = await c.CallToolAsync("texture_export", new Dictionary<string, object?> { ["target"] = "face", ["kind"] = "zzz" });
        Assert.True(res.IsError);
        Assert.Contains("BAD_ARGS", Text(res));
    }

    [Fact]
    public async Task TextureImportActions()
    {
        await using var c = await StartAsync();
        var (cmd, args) = await Call(c, "texture_import", new() { ["action"] = "import", ["target"] = "face", ["file"] = "imports/a.png", ["resize"] = true, ["mode"] = "under" });
        Assert.Equal("texture.import", cmd);
        Assert.Equal("imports/a.png", (string)args["file"]!);
        Assert.True((bool)args["resize"]!);
        Assert.Equal("under", (string)args["mode"]!);
        var (cmd2, args2) = await Call(c, "texture_import", new() { ["action"] = "import", ["target"] = "hair:front", ["task"] = "20261214-153000-x" });
        Assert.Equal("20261214-153000-x", (string)args2["task"]!);
        Assert.Null(args2["file"]);
        Assert.Equal("texture.restore", (await Call(c, "texture_import", new() { ["action"] = "restore", ["target"] = "face" })).cmd);
        Assert.Equal("texture.undo", (await Call(c, "texture_import", new() { ["action"] = "undo" })).cmd);
    }

    [Fact]
    public async Task TextureImportValidatesBeforeCallingThePlugin()
    {
        await using var c = await StartAsync();
        foreach (var args in new[]
        {
            new Dictionary<string, object?> { ["action"] = "paint" },
            new Dictionary<string, object?> { ["action"] = "import" }
        })
        {
            var res = await c.CallToolAsync("texture_import", args);
            Assert.True(res.IsError);
            Assert.Contains("BAD_ARGS", Text(res));
        }
    }

    [Fact]
    public async Task MaterialActions()
    {
        await using var c = await StartAsync();
        Assert.Equal("material.list", (await Call(c, "material", new() { ["action"] = "list" })).cmd);
        Assert.Equal("material.get", (await Call(c, "material", new() { ["action"] = "get", ["target"] = "hair:front" })).cmd);
        var (cmd, args) = await Call(c, "material", new()
        {
            ["action"] = "set", ["target"] = "body", ["material"] = "cf_m_body",
            ["properties"] = new Dictionary<string, object?> { ["rimV"] = 0.25, ["Color"] = "#ffcc99", ["Gloss"] = null }
        });
        Assert.Equal("material.set", cmd);
        Assert.Equal(0.25, (double)args["properties"]!["rimV"]!);
        Assert.Equal("#ffcc99", (string)args["properties"]!["Color"]!);
        Assert.Null(args["properties"]!["Gloss"]);
        Assert.True(((JsonObject)args["properties"]!).ContainsKey("Gloss"));

        var bad = await c.CallToolAsync("material", new Dictionary<string, object?> { ["action"] = "set", ["target"] = "body" });
        Assert.True(bad.IsError);
    }

    [Fact]
    public async Task PluginErrorsPassThroughWithTheirHint()
    {
        await using var c = await StartAsync();
        var res = await c.CallToolAsync("material", new Dictionary<string, object?>
        {
            ["action"] = "set", ["target"] = "body", ["properties"] = new Dictionary<string, object?> { ["Boom"] = 1 }
        });
        Assert.True(res.IsError);
        Assert.Contains("UNSUPPORTED", Text(res));
        Assert.Contains("install it", Text(res));
    }

    [Fact]
    public async Task WorkspaceAndPaintTaskMapping()
    {
        await using var c = await StartAsync();
        Assert.Equal("workspace.info", (await Call(c, "workspace_info", new())).cmd);
        var (cmd, args) = await Call(c, "paint_task", new()
        {
            ["action"] = "create", ["title"] = "Freckles", ["goal"] = "light freckles",
            ["targets"] = new List<object?> { "face", new Dictionary<string, object?> { ["target"] = "clothes:top", ["mode"] = "replace", ["scale"] = 2 } }
        });
        Assert.Equal("task.create", cmd);
        Assert.Equal("Freckles", (string)args["title"]!);
        Assert.Equal(2, args["targets"]!.AsArray().Count);
        Assert.Equal("replace", (string)args["targets"]![1]!["mode"]!);
        var (cmd2, args2) = await Call(c, "paint_task", new() { ["action"] = "status", ["task"] = "20261214-153000-freckles" });
        Assert.Equal("task.status", cmd2);
        Assert.Equal("20261214-153000-freckles", (string)args2["task"]!);

        foreach (var bad in new[]
        {
            new Dictionary<string, object?> { ["action"] = "status" },
            new Dictionary<string, object?> { ["action"] = "create", ["title"] = "x" },
            new Dictionary<string, object?> { ["action"] = "create", ["targets"] = new List<object?> { "face" } },
            new Dictionary<string, object?> { ["action"] = "delete" }
        })
            Assert.True((await c.CallToolAsync("paint_task", bad)).IsError);
    }
}
