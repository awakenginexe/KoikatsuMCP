using System.Text.Json.Nodes;
using KoikatuMakerMCP.Core;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests.Assets;

/// <summary>Asset tools through the real MCP stdio server and a fake plugin that echoes which command it got and with what arguments.</summary>
public sealed class AssetToolsTests : IDisposable
{
    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-assets-" + Guid.NewGuid().ToString("N"));
    private FakePlugin? plugin;

    public void Dispose()
    {
        plugin?.Dispose();
        try { Directory.Delete(gameDir, true); } catch { }
    }

    private static readonly string[] Commands =
    {
        "asset.categories", "asset.search", "asset.apply", "asset.color", "accessory.set",
        "deps.list", "deps.card", "catalog.refresh", "asset.batch", "hair.transform", "outfit", "preview", "texture.check",
    };

    private async Task<McpClient> StartAsync()
    {
        Directory.CreateDirectory(gameDir);
        plugin = new FakePlugin(gameDir, "tok", reg =>
        {
            foreach (string name in Commands)
            {
                string captured = name;
                reg.Register(captured, captured, "{}", false, ctx => new Dictionary<string, object> { ["cmd"] = captured, ["args"] = ctx.Args });
            }
            reg.Register("asset.worn", "w", "{}", false, ctx => throw new CommandException(ErrorCodes.NotFound, "no such item", "search again"));
            reg.Register("asset.sheet", "sheet", "{}", false, ctx => new Dictionary<string, object>
            {
                ["legend"] = new List<object> { new Dictionary<string, object> { ["n"] = 1, ["id"] = "vanilla:1", ["name"] = "x" } },
                ["images"] = new List<object> { new Dictionary<string, object> { ["mime"] = "image/png", ["label"] = "sheet", ["b64"] = FakePlugin.TinyPng } },
            });
        });
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-assets-test",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?> { ["KOIKATU_DIR"] = gameDir, ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs") },
        });
        return await McpClient.CreateAsync(transport);
    }

    private static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private static JsonNode Echo(CallToolResult r)
    {
        Assert.NotEqual(true, r.IsError);
        return JsonNode.Parse(Text(r))!;
    }

    private static Dictionary<string, object?> A(params (string, object?)[] kv) => kv.ToDictionary(p => p.Item1, p => p.Item2);

    [Fact]
    public async Task MakerEditToolsForwardTypedValuesAndOmitUnsetFields()
    {
        await using var client = await StartAsync();
        var copy = Echo(await client.CallToolAsync("outfit", A(("action", "copy"), ("source", "casual"), ("coordinate", 6))));
        Assert.Equal(6, (int)copy["args"]!["coordinate"]!);
        Assert.Equal("casual", (string)copy["args"]!["source"]!);
        var view = Echo(await client.CallToolAsync("preview", A(("action", "set"), ("blink", false), ("time", 0.25))));
        Assert.Equal(3, view["args"]!.AsObject().Count);
        Assert.False((bool)view["args"]!["blink"]!);
        var hair = Echo(await client.CallToolAsync("hair_transform", A(("target", "hair_side"), ("rot", new[] { 0, 2, -5 }))));
        Assert.Equal(-5, (int)hair["args"]!["rot"]![2]!);
        var changes = new[] { new { target = "socks", colors = new[] { "#ABCDEF" } } };
        var batch = Echo(await client.CallToolAsync("asset_batch", A(("items", changes))));
        Assert.Equal("#ABCDEF", (string)batch["args"]!["items"]![0]!["colors"]![0]!);
        var check = Echo(await client.CallToolAsync("texture_import", A(("action", "import"), ("target", "clothes:top"), ("file", "imports/test.png"), ("dry_run", true))));
        Assert.Equal("texture.check", (string)check["cmd"]!);
    }

    [Fact]
    public async Task AssetToolsAllDocumented()
    {
        await using var client = await StartAsync();
        string[] names = { "asset_search", "asset_sheet", "asset_worn", "asset_apply", "accessory_set", "deps", "catalog_refresh", "asset_batch", "hair_transform", "outfit", "preview" };
        var tools = (await client.ListToolsAsync()).Where(t => names.Contains(t.Name)).ToList();
        Assert.Equal(names.Length, tools.Count);
        foreach (var t in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
            var props = t.JsonSchema.GetProperty("properties");
            foreach (var p in props.EnumerateObject())
                Assert.True(p.Value.TryGetProperty("description", out _), t.Name + "." + p.Name + " has no description");
        }
    }

    [Fact]
    public async Task SearchWithoutArgumentsListsCategories()
    {
        await using var client = await StartAsync();
        var json = Echo(await client.CallToolAsync("asset_search", A()));
        Assert.Equal("asset.categories", (string)json["cmd"]!);
    }

    [Fact]
    public async Task SearchMapsArgumentsOneToOne()
    {
        await using var client = await StartAsync();
        var json = Echo(await client.CallToolAsync("asset_search", A(("category", "clothes_top"), ("query", "sailor"), ("source", "mod"), ("offset", 20), ("limit", 5))));
        Assert.Equal("asset.search", (string)json["cmd"]!);
        var args = json["args"]!;
        Assert.Equal("clothes_top", (string)args["category"]!);
        Assert.Equal("sailor", (string)args["query"]!);
        Assert.Equal("mod", (string)args["source"]!);
        Assert.Equal(20, (int)args["offset"]!);
        Assert.Equal(5, (int)args["limit"]!);
        Assert.Null(args["sex"]);
    }

    [Fact]
    public async Task SheetReturnsANativeImageAndTheLegend()
    {
        await using var client = await StartAsync();
        var res = await client.CallToolAsync("asset_sheet", A(("category", "acc_neck"), ("ids", new[] { "vanilla:1" })));
        Assert.NotEqual(true, res.IsError);
        Assert.Single(res.Content.OfType<ImageContentBlock>());
        Assert.Contains("\"legend\"", Text(res));
        Assert.DoesNotContain(FakePlugin.TinyPng, Text(res));
    }

    [Fact]
    public async Task ApplyWithIdUsesApplyAndWithoutIdRecolours()
    {
        await using var client = await StartAsync();
        var apply = Echo(await client.CallToolAsync("asset_apply", A(("target", "accessory"), ("id", "vanilla:5"), ("slot", 3), ("category", "acc_neck"), ("parent", "a_n_neck"))));
        Assert.Equal("asset.apply", (string)apply["cmd"]!);
        Assert.Equal(3, (int)apply["args"]!["slot"]!);
        Assert.Equal("acc_neck", (string)apply["args"]!["category"]!);

        var color = Echo(await client.CallToolAsync("asset_apply", A(("target", "hair_front"), ("colors", new object?[] { "#112233", null, null, "#000000" }), ("length", 0.5))));
        Assert.Equal("asset.color", (string)color["cmd"]!);
        var colors = color["args"]!["colors"]!.AsArray();
        Assert.Equal(4, colors.Count);
        Assert.Equal("#112233", (string)colors[0]!);
        Assert.Null(colors[1]);
        Assert.Equal(0.5, (double)color["args"]!["length"]!);
    }

    [Fact]
    public async Task ClothesPatternsAndTilingKeepTheirShape()
    {
        await using var client = await StartAsync();
        var json = Echo(await client.CallToolAsync("asset_apply", A(("target", "top"), ("patterns", new object?[] { "vanilla:3", null }), ("tiling", new object?[] { new[] { 2.0, 3.0 } }))));
        var args = json["args"]!;
        Assert.Equal("vanilla:3", (string)args["patterns"]![0]!);
        Assert.Null(args["patterns"]![1]);
        Assert.Equal(3.0, (double)args["tiling"]![0]![1]!);
    }

    [Fact]
    public async Task AccessorySetSendsVectors()
    {
        await using var client = await StartAsync();
        var json = Echo(await client.CallToolAsync("accessory_set", A(("slot", 2), ("pos", new[] { 1.0, 2.0, 3.0 }), ("scl", new[] { 1.5, 1.5, 1.5 }), ("add", true))));
        Assert.Equal("accessory.set", (string)json["cmd"]!);
        Assert.Equal(2.0, (double)json["args"]!["pos"]![1]!);
        Assert.True((bool)json["args"]!["add"]!);
        Assert.Null(json["args"]!["rot"]);
    }

    [Fact]
    public async Task DepsRoutesByActionAndRejectsAnUnknownOne()
    {
        await using var client = await StartAsync();
        var list = Echo(await client.CallToolAsync("deps", A(("action", "list"), ("coordinate", "all"))));
        Assert.Equal("deps.list", (string)list["cmd"]!);
        Assert.Equal("all", (string)list["args"]!["coordinate"]!);

        var numeric = Echo(await client.CallToolAsync("deps", A(("action", "list"), ("coordinate", "2"))));
        Assert.Equal(2, (int)numeric["args"]!["coordinate"]!);

        var card = Echo(await client.CallToolAsync("deps", A(("action", "card"), ("path", "cards/a.png"))));
        Assert.Equal("deps.card", (string)card["cmd"]!);
        Assert.Equal("cards/a.png", (string)card["args"]!["path"]!);

        var bad = await client.CallToolAsync("deps", A(("action", "nope")));
        Assert.Equal(true, bad.IsError);
        Assert.Contains("BAD_ARGS", Text(bad));
    }

    [Fact]
    public async Task PluginErrorsPassThroughWithHint()
    {
        await using var client = await StartAsync();
        var res = await client.CallToolAsync("asset_worn", A());
        Assert.Equal(true, res.IsError);
        var json = JsonNode.Parse(Text(res))!;
        Assert.Equal("NOT_FOUND", (string)json["error"]!);
        Assert.Equal("search again", (string)json["hint"]!);
    }

    [Fact]
    public async Task CatalogRefreshCallsThePluginCommand()
    {
        await using var client = await StartAsync();
        var json = Echo(await client.CallToolAsync("catalog_refresh", A()));
        Assert.Equal("catalog.refresh", (string)json["cmd"]!);
    }
}
