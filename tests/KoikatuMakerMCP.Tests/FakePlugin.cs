using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Net;

namespace KoikatuMakerMCP.Tests;

/// <summary>A stand-in for the game plugin: the real LineServer + Dispatcher with a few canned commands.</summary>
internal sealed class FakePlugin : IDisposable
{
    public const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
    private readonly ManualResetEventSlim stop = new();
    private readonly Thread pump;
    public readonly LineServer Server;
    public readonly string Token;
    public readonly int Port;
    public readonly Dispatcher Dispatcher;

    public FakePlugin(string gameDir, string token, Action<CommandRegistry>? extra = null)
    {
        Token = token;
        var reg = new CommandRegistry();
        reg.Register("echo", "echo", "{}", false, ctx => new Dictionary<string, object> { ["args"] = ctx.Args });
        reg.Register("fail", "fail", "{}", false, ctx => throw new CommandException(ErrorCodes.NotFound, "gone", "look elsewhere"));
        reg.Register("sleep", "sleep a coroutine", "{}", false, ctx => Sleep(ctx));
        reg.Register("sys.info", "info", "{}", false, ctx => new Dictionary<string, object>
        {
            ["plugin"] = new Dictionary<string, object> { ["name"] = "fake", ["version"] = "0.0.0" },
            ["mode"] = "Maker", ["makerReady"] = true
        });
        reg.Register("sys.log", "log", "{}", false, ctx => new Dictionary<string, object> { ["lines"] = new List<object> { "line one", "line two" } });
        reg.Register("fake.shot", "returns an image", "{}", false, ctx => new Dictionary<string, object>
        {
            ["view"] = "front",
            ["images"] = new List<object> { new Dictionary<string, object> { ["mime"] = "image/png", ["label"] = "front", ["b64"] = TinyPng } }
        });
        extra?.Invoke(reg);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var host = new ManualHost();
        Dispatcher = new Dispatcher(reg, host, () => sw.ElapsedMilliseconds, null, null);

        Server = new LineServer(token, () => new Dictionary<string, object> { ["plugin"] = "fake", ["mode"] = "Maker" }, OnMessage, null);
        Port = Server.Start(20000 + Random.Shared.Next(20000), 50);

        pump = new Thread(() => { while (!stop.IsSet) { host.Tick(); Dispatcher.Pump(8); Thread.Sleep(2); } }) { IsBackground = true };
        pump.Start();

        string dir = Path.Combine(gameDir, "BepInEx", "KoikatuMakerMCP");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "endpoint.json"), Json.Serialize(new Dictionary<string, object>
        {
            ["host"] = "127.0.0.1", ["port"] = Port, ["token"] = token, ["pid"] = Environment.ProcessId
        }));
    }

    private static System.Collections.IEnumerator Sleep(CommandContext ctx) { ctx.Result = "slept"; yield return null; }

    private void OnMessage(LineServer.ClientConnection c, Dictionary<string, object> msg)
    {
        if ((string)msg["t"] != "req") return;
        msg.TryGetValue("args", out var a);
        Dispatcher.Enqueue(new PendingRequest
        {
            Id = msg["id"], Command = (string)msg["cmd"], TimeoutMs = 5000,
            Args = (a as Dictionary<string, object>) ?? new(), Reply = line => c.Send(line)
        });
    }

    public void Dispose() { stop.Set(); Server.Stop(); }
}

