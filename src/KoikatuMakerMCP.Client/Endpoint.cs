using System.Diagnostics;
using System.Text.Json.Nodes;

namespace KoikatuMakerMCP.Client;

/// <summary>Where the running game's plugin is listening (read from the endpoint.json the plugin writes at start-up).</summary>
public sealed record Endpoint(string Host, int Port, string Token, int Pid, string SourceFile)
{
    public const string RelativePath = "BepInEx/KoikatuMakerMCP/endpoint.json";

    /// <summary>Resolve the game folder: explicit argument, then KOIKATU_DIR.</summary>
    public static string? ResolveGameDir(string? explicitDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir)) return explicitDir;
        var env = Environment.GetEnvironmentVariable("KOIKATU_DIR");
        return string.IsNullOrWhiteSpace(env) ? null : env;
    }

    public static Endpoint Discover(string? gameDir, string? endpointFile = null)
    {
        string file;
        if (!string.IsNullOrWhiteSpace(endpointFile)) file = endpointFile;
        else
        {
            var dir = ResolveGameDir(gameDir)
                ?? throw new PluginException(PluginException.Codes.NotConfigured,
                    "The Koikatsu folder is not configured.",
                    "Set KOIKATU_DIR to your Koikatsu installation in the MCP server config.");
            file = Path.Combine(dir, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        if (!File.Exists(file))
            throw new PluginException(PluginException.Codes.GameNotRunning,
                "No running Koikatsu with the KoikatuMakerMCP plugin was found.",
                $"Start the game (Koikatu.exe) with the plugin installed. Looked for: {file}");

        JsonObject doc;
        try { doc = (JsonObject)JsonNode.Parse(File.ReadAllText(file))!; }
        catch (Exception e)
        {
            throw new PluginException(PluginException.Codes.Protocol, "endpoint.json is unreadable: " + e.Message,
                "Restart the game so the plugin rewrites it.");
        }

        int pid = (int?)doc["pid"] ?? 0;
        if (pid > 0 && !IsProcessAlive(pid))
            throw new PluginException(PluginException.Codes.GameNotRunning,
                $"The endpoint file is stale (game process {pid} is gone).",
                "Start the game again.");

        return new Endpoint((string?)doc["host"] ?? "127.0.0.1", (int?)doc["port"] ?? 0,
            (string?)doc["token"] ?? "", pid, file);
    }

    private static bool IsProcessAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }
}

