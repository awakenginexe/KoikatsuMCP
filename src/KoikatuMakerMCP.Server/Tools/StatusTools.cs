using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace KoikatuMakerMCP.Server.Tools;

[McpServerToolType]
public sealed class StatusTools(PluginSession session)
{
    [McpServerTool(Name = "maker_status", ReadOnly = true, Idempotent = true)]
    [Description("Connection and Chara Maker state in one call: whether the game is running with the plugin, game mode " +
                 "(Title/Maker/MakerLoading/...), whether a character is loaded and ready, detected integrations (ABMX, overlays, " +
                 "MaterialEditor...), workspace and active character id, name, sex, outfit and revision. Start each task here. " +
                 "This refreshes edit preconditions. Read the requested live values next. After a conflict reconcile changes before writing.")]
    public async Task<CallToolResult> MakerStatus(CancellationToken ct)
    {
        var info = await session.RunAsync("sys.info", null, TimeSpan.FromSeconds(15), ct);
        return info;
    }

    [McpServerTool(Name = "plugin_log", ReadOnly = true)]
    [Description("Recent BepInEx log lines from the game (diagnostics). Use when a tool fails unexpectedly.")]
    public Task<CallToolResult> PluginLog(
        [Description("Number of lines (1-1000).")] int tail = 100,
        [Description("Only lines containing this text (case-insensitive).")] string? contains = null,
        CancellationToken ct = default)
    {
        var args = new JsonObject { ["tail"] = Math.Clamp(tail, 1, 1000) };
        if (!string.IsNullOrEmpty(contains)) args["contains"] = contains;
        return session.RunAsync("sys.log", args, TimeSpan.FromSeconds(15), ct);
    }
}
