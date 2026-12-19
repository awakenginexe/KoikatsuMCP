using System.Text.Json.Nodes;
using KoikatuMakerMCP.Server;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace KoikatuMakerMCP.Tests;

/// <summary>
/// Real MCP client (official SDK) -> real server process over stdio -> fake plugin over TCP.
/// Proves the protocol surface a vision-capable client sees: tool list, structured errors, native image blocks.
/// </summary>
public sealed class McpStdioTests : IDisposable
{
    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-mcp-" + Guid.NewGuid().ToString("N"));
    private FakePlugin? plugin;

    public void Dispose()
    {
        plugin?.Dispose();
        try { Directory.Delete(gameDir, true); } catch { }
    }

    private async Task<McpClient> StartAsync(bool withPlugin)
    {
        Directory.CreateDirectory(gameDir);
        if (withPlugin) plugin = new FakePlugin(gameDir, "tok");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "kk-test",
            Command = "dotnet",
            Arguments = [typeof(KoikatuMakerMCP.Server.PluginSession).Assembly.Location],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["KOIKATU_DIR"] = gameDir,
                ["KKMCP_LOG_DIR"] = Path.Combine(gameDir, "logs")
            }
        });
        return await McpClient.CreateAsync(transport);
    }

    private static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    [Fact]
    public async Task ListsTheStatusTool()
    {
        await using var client = await StartAsync(true);
        var tools = await client.ListToolsAsync();
        Assert.Contains(tools, t => t.Name == "maker_status");
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));
    }

    [Fact]
    public async Task StatusToolRelaysPluginInfo()
    {
        await using var client = await StartAsync(true);
        var res = await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
        Assert.NotEqual(true, res.IsError);
        var json = JsonNode.Parse(Text(res))!;
        Assert.Equal("Maker", (string)json["mode"]!);
        Assert.Equal("fake", (string)json["plugin"]!["name"]!);
    }

    [Fact]
    public async Task GameNotRunningIsAStructuredToolErrorWithAHint()
    {
        await using var client = await StartAsync(false);
        var res = await client.CallToolAsync("maker_status", new Dictionary<string, object?>());
        Assert.Equal(true, res.IsError);
        var json = JsonNode.Parse(Text(res))!;
        Assert.Equal("GAME_NOT_RUNNING", (string)json["error"]!);
        Assert.False(string.IsNullOrEmpty((string?)json["hint"]));
    }

    [Fact]
    public void PluginImagesBecomeNativeImageBlocksNotBase64Text()
    {
        var result = JsonNode.Parse("{\"view\":\"front\",\"images\":[{\"mime\":\"image/png\",\"label\":\"front\",\"b64\":\"" + FakePlugin.TinyPng + "\"}]}");
        var tool = PluginSession.ToResult(result);

        var image = Assert.Single(tool.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(Convert.FromBase64String(FakePlugin.TinyPng), image.DecodedData.ToArray());
        string text = string.Concat(tool.Content.OfType<TextContentBlock>().Select(t => t.Text));
        Assert.DoesNotContain(FakePlugin.TinyPng, text);
        Assert.Contains("\"view\":\"front\"", text);
    }
}
