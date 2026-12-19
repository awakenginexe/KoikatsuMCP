using System.Text.Json;
using System.Text.Json.Nodes;
using KoikatuMakerMCP.Client;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace KoikatuMakerMCP.Server;

/// <summary>Singleton owning the connection to the game plugin; tools call it and get MCP-shaped results.</summary>
public sealed class PluginSession : IDisposable
{
    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ILogger<PluginSession> log;

    public PluginConnection Connection { get; }

    public PluginSession(ILogger<PluginSession> log)
    {
        this.log = log;
        Connection = new PluginConnection(new PluginConnectionOptions
        {
            GameDir = Environment.GetEnvironmentVariable("KOIKATU_DIR"),
            EndpointFile = Environment.GetEnvironmentVariable("KKMCP_ENDPOINT_FILE"),
            ClientName = "KoikatuMakerMCP.Server/0.3.0",
            Log = s => log.LogInformation("{Message}", s)
        });
    }

    /// <summary>
    /// Run a plugin command and convert the outcome to an MCP result. Plugin errors become isError results
    /// carrying {error, message, hint} so the model can react; they are never thrown into the SDK.
    /// Any "images":[{mime,b64}] array in the plugin result is turned into native MCP image blocks.
    /// </summary>
    public async Task<CallToolResult> RunAsync(string command, JsonObject? args = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        try
        {
            JsonNode? result = await Connection.CallAsync(command, args, timeout, ct).ConfigureAwait(false);
            return ToResult(result);
        }
        catch (PluginException e)
        {
            log.LogWarning("{Command} failed: {Error}", command, e);
            return ErrorResult(e);
        }
    }

    public static CallToolResult ToResult(JsonNode? result)
    {
        var content = new List<ContentBlock>();
        if (result is JsonObject obj && obj["images"] is JsonArray images)
        {
            obj.Remove("images");
            var shots = new List<ContentBlock>();
            foreach (var img in images.OfType<JsonObject>())
            {
                string? b64 = (string?)img["b64"];
                if (string.IsNullOrEmpty(b64)) continue;
                string mime = (string?)img["mime"] ?? "image/png";
                shots.Add(ImageContentBlock.FromBytes(Convert.FromBase64String(b64), mime));
                if (img["label"] is JsonValue label) content.Add(new TextContentBlock { Text = "[image] " + (string?)label });
            }
            if (obj.Count > 0) content.Insert(0, new TextContentBlock { Text = ToolNames.RewriteStrings(obj)!.ToJsonString(Compact) });
            content.AddRange(shots);
            return new CallToolResult { Content = content };
        }

        content.Add(new TextContentBlock { Text = ToolNames.RewriteStrings(result)?.ToJsonString(Compact) ?? "null" });
        return new CallToolResult { Content = content };
    }

    public static CallToolResult ErrorResult(PluginException e)
    {
        var o = new JsonObject { ["error"] = e.Code, ["message"] = e.Message };
        if (e.Hint is not null) o["hint"] = e.Hint;
        if (e.Payload is not null) o["data"] = e.Payload.DeepClone();
        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = ToolNames.RewriteStrings(o)!.ToJsonString(Compact) }] };
    }

    public void Dispose() => Connection.Dispose();
}
