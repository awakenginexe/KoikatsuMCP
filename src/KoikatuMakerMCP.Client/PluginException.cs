using System.Text.Json.Nodes;

namespace KoikatuMakerMCP.Client;

/// <summary>A structured failure from the game plugin or from the connection to it.</summary>
public sealed class PluginException : Exception
{
    public string Code { get; }
    public string? Hint { get; }
    public JsonNode? Payload { get; }

    public PluginException(string code, string message, string? hint = null, JsonNode? payload = null)
        : base(message)
    {
        Code = code;
        Hint = hint;
        Payload = payload;
    }

    /// <summary>Errors produced on the client side (not by a command handler).</summary>
    public static class Codes
    {
        public const string GameNotRunning = "GAME_NOT_RUNNING";
        public const string NotConfigured = "NOT_CONFIGURED";
        public const string ConnectionLost = "CONNECTION_LOST";
        public const string ClientTimeout = "CLIENT_TIMEOUT";
        public const string Protocol = "PROTOCOL_ERROR";
        public const string AuthFailed = "AUTH_FAILED";
    }

    public override string ToString() => $"{Code}: {Message}" + (Hint is null ? "" : $" (hint: {Hint})");
}

