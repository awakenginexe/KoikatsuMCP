using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace KoikatuMakerMCP.Client;

public sealed class PluginConnectionOptions
{
    public string? GameDir { get; init; }
    public string? EndpointFile { get; init; }
    public string ClientName { get; init; } = "KoikatuMakerMCP.Client";
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public Action<string>? Log { get; init; }
}

/// <summary>
/// Client side of the plugin's NDJSON protocol: discovers the running game, authenticates, correlates
/// requests with responses, and transparently reconnects (re-reading endpoint.json, so a restarted game works).
/// Calls are never silently retried: a command may already have changed game state.
/// </summary>
public sealed class PluginConnection : IDisposable
{
    public const int ProtocolVersion = 1;
    private static readonly TimeSpan TimeoutGrace = TimeSpan.FromSeconds(5);

    private readonly PluginConnectionOptions opt;
    private readonly SemaphoreSlim connectGate = new(1, 1);
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> pending = new();
    private long nextId;
    private Session? session;

    public PluginConnection(PluginConnectionOptions options) { opt = options; }

    /// <summary>The plugin's hello_ack of the current connection (version, pid, mode...), if connected.</summary>
    public JsonObject? Hello { get; private set; }

    public bool IsConnected => session is { Dead: false };

    /// <summary>Server-pushed events, e.g. "mode.changed". Raised on a background thread.</summary>
    public event Action<string, JsonNode?>? EventReceived;

    private sealed class Session
    {
        public required TcpClient Tcp { get; init; }
        public required NetworkStream Stream { get; init; }
        public required StreamReader Reader { get; init; }
        public required CancellationTokenSource Cts { get; init; }
        public volatile bool Dead;
    }

    public async Task EnsureConnectedAsync(CancellationToken ct = default)
    {
        if (session is { Dead: false }) return;
        await connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (session is { Dead: false }) return;

            var ep = Endpoint.Discover(opt.GameDir, opt.EndpointFile);
            var tcp = new TcpClient { NoDelay = true };
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(opt.ConnectTimeout);
            try
            {
                await tcp.ConnectAsync(ep.Host, ep.Port, connectCts.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                tcp.Dispose();
                if (ct.IsCancellationRequested) throw;
                throw new PluginException(PluginException.Codes.GameNotRunning,
                    $"Could not connect to the plugin at {ep.Host}:{ep.Port}.",
                    "The game may still be starting or has crashed. Check the BepInEx log.");
            }

            var stream = tcp.GetStream();
            var reader = new StreamReader(stream, new UTF8Encoding(false), false, 1 << 16);
            var s = new Session { Tcp = tcp, Stream = stream, Reader = reader, Cts = new CancellationTokenSource() };

            try
            {
                var hello = new JsonObject
                {
                    ["t"] = "hello", ["token"] = ep.Token, ["client"] = opt.ClientName, ["proto"] = ProtocolVersion
                };
                await WriteLineAsync(s, hello.ToJsonString(), connectCts.Token).ConfigureAwait(false);
                string? line = await reader.ReadLineAsync(connectCts.Token).ConfigureAwait(false);
                if (line is null) throw new PluginException(PluginException.Codes.Protocol, "The plugin closed the connection during the handshake.");
                var ack = JsonNode.Parse(line) as JsonObject
                    ?? throw new PluginException(PluginException.Codes.Protocol, "Unexpected handshake reply.");
                string? t = (string?)ack["t"];
                if (t == "err")
                    throw new PluginException(PluginException.Codes.AuthFailed, (string?)ack["message"] ?? "Handshake rejected.",
                        "Restart the game so a fresh endpoint.json is written.");
                if (t != "hello_ack")
                    throw new PluginException(PluginException.Codes.Protocol, "Expected hello_ack, got '" + t + "'.");
                Hello = ack;
            }
            catch (Exception e) when (e is not PluginException)
            {
                tcp.Dispose();
                if (ct.IsCancellationRequested) throw;
                throw new PluginException(PluginException.Codes.Protocol, "Handshake failed: " + e.Message);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }

            session = s;
            opt.Log?.Invoke($"Connected to plugin on port {ep.Port} (pid {ep.Pid}).");
            _ = Task.Run(() => ReadLoopAsync(s));
        }
        finally { connectGate.Release(); }
    }

    /// <summary>Invoke a plugin command. Throws <see cref="PluginException"/> for any failure.</summary>
    public async Task<JsonNode?> CallAsync(string command, JsonObject? args = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        TimeSpan to = timeout ?? TimeSpan.FromSeconds(30);
        await EnsureConnectedAsync(ct).ConfigureAwait(false);
        var s = session ?? throw new PluginException(PluginException.Codes.ConnectionLost, "Not connected.");

        long id = Interlocked.Increment(ref nextId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = tcs;
        try
        {
            var req = new JsonObject
            {
                ["t"] = "req", ["id"] = id, ["cmd"] = command,
                ["args"] = args?.DeepClone() ?? new JsonObject(),
                ["timeout_ms"] = (int)to.TotalMilliseconds
            };
            await WriteLineAsync(s, req.ToJsonString(), ct).ConfigureAwait(false);

            JsonObject res;
            try { res = await tcs.Task.WaitAsync(to + TimeoutGrace, ct).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                try { await WriteLineAsync(s, new JsonObject { ["t"] = "cancel", ["id"] = id }.ToJsonString(), CancellationToken.None).ConfigureAwait(false); }
                catch (Exception) { /* connection already gone */ }
                throw new PluginException(PluginException.Codes.ClientTimeout,
                    $"No answer from the game for '{command}' within {to.TotalSeconds:0.#}s.",
                    "The game may be frozen or busy loading; check it, then retry.");
            }

            if ((bool?)res["ok"] == true) return res["result"]?.DeepClone();
            var err = res["error"] as JsonObject;
            throw new PluginException((string?)err?["code"] ?? "UNKNOWN", (string?)err?["message"] ?? "Unknown error.",
                (string?)err?["hint"], err?["data"]?.DeepClone());
        }
        finally { pending.TryRemove(id, out _); }
    }

    private async Task WriteLineAsync(Session s, string json, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
        await writeGate.WaitAsync(ct).ConfigureAwait(false);
        try { await s.Stream.WriteAsync(bytes, ct).ConfigureAwait(false); await s.Stream.FlushAsync(ct).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            Kill(s);
            throw new PluginException(PluginException.Codes.ConnectionLost, "Lost the connection to the game.", "Check that the game is still running.");
        }
        finally { writeGate.Release(); }
    }

    private async Task ReadLoopAsync(Session s)
    {
        try
        {
            while (true)
            {
                string? line = await s.Reader.ReadLineAsync(s.Cts.Token).ConfigureAwait(false);
                if (line is null) break;
                if (line.Length == 0) continue;

                JsonObject? msg;
                try { msg = JsonNode.Parse(line) as JsonObject; }
                catch (Exception) { continue; }
                if (msg is null) continue;

                switch ((string?)msg["t"])
                {
                    case "res":
                        if ((long?)msg["id"] is long id && pending.TryRemove(id, out var tcs)) tcs.TrySetResult(msg);
                        break;
                    case "evt":
                        try { EventReceived?.Invoke((string?)msg["name"] ?? "", msg["data"]?.DeepClone()); }
                        catch (Exception) { /* subscriber bug must not kill the loop */ }
                        break;
                    case "err":
                        opt.Log?.Invoke("Plugin error: " + (string?)msg["message"]);
                        break;
                }
            }
        }
        catch (Exception) { /* connection ended */ }
        finally
        {
            Kill(s);
            opt.Log?.Invoke("Connection to the game closed.");
        }
    }

    private void Kill(Session s)
    {
        if (s.Dead) return;
        s.Dead = true;
        try { s.Cts.Cancel(); } catch (Exception) { }
        try { s.Tcp.Dispose(); } catch (Exception) { }
        foreach (var kv in pending)
            if (pending.TryRemove(kv.Key, out var tcs))
                tcs.TrySetException(new PluginException(PluginException.Codes.ConnectionLost,
                    "The connection to the game was lost while a command was running.",
                    "The game may have crashed or been closed. Restart it and re-check state before retrying."));
    }

    public void Dispose()
    {
        var s = session;
        if (s != null) Kill(s);
    }
}
