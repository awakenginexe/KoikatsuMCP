using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using KoikatuMakerMCP.Client;
using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Net;
using Xunit;

namespace KoikatuMakerMCP.Tests;

/// <summary>Plugin-side LineServer + Dispatcher (real code) talking to the real PluginConnection over loopback TCP.</summary>
public sealed class EndToEndTests : IDisposable
{
    private readonly string gameDir = Path.Combine(Path.GetTempPath(), "kkmcp-e2e-" + Guid.NewGuid().ToString("N"));
    private readonly List<FakePlugin> plugins = new();

    private FakePlugin StartPlugin(string token = "secret-token")
    {
        var p = new FakePlugin(gameDir, token);
        plugins.Add(p);
        return p;
    }

    private PluginConnection NewClient() => new(new PluginConnectionOptions { GameDir = gameDir, ConnectTimeout = TimeSpan.FromSeconds(3) });

    public void Dispose()
    {
        foreach (var p in plugins) p.Dispose();
        try { Directory.Delete(gameDir, true); } catch { }
    }

    [Fact]
    public async Task CallRoundTripsArguments()
    {
        StartPlugin();
        using var c = NewClient();
        var res = await c.CallAsync("echo", new JsonObject { ["x"] = 5, ["s"] = "ü€", ["n"] = new JsonArray(1, 2) });
        Assert.Equal(5, (int)res!["args"]!["x"]!);
        Assert.Equal("ü€", (string)res["args"]!["s"]!);
        Assert.Equal("fake", (string)c.Hello!["plugin"]!);
    }

    [Fact]
    public async Task PluginErrorsSurfaceAsPluginException()
    {
        StartPlugin();
        using var c = NewClient();
        var e = await Assert.ThrowsAsync<PluginException>(() => c.CallAsync("fail"));
        Assert.Equal("NOT_FOUND", e.Code);
        Assert.Equal("look elsewhere", e.Hint);
    }

    [Fact]
    public async Task UnknownCommandIsAnError()
    {
        StartPlugin();
        using var c = NewClient();
        var e = await Assert.ThrowsAsync<PluginException>(() => c.CallAsync("does.not.exist"));
        Assert.Equal(ErrorCodes.UnknownCommand, e.Code);
    }

    [Fact]
    public async Task WrongTokenIsRejected()
    {
        var p = StartPlugin("right");
        File.WriteAllText(Path.Combine(gameDir, "BepInEx", "KoikatuMakerMCP", "endpoint.json"),
            Json.Serialize(new Dictionary<string, object> { ["host"] = "127.0.0.1", ["port"] = p.Port, ["token"] = "wrong", ["pid"] = Environment.ProcessId }));
        using var c = NewClient();
        var e = await Assert.ThrowsAsync<PluginException>(() => c.CallAsync("echo"));
        Assert.Equal(PluginException.Codes.AuthFailed, e.Code);
    }

    [Fact]
    public async Task MissingEndpointMeansGameNotRunning()
    {
        using var c = NewClient();
        var e = await Assert.ThrowsAsync<PluginException>(() => c.CallAsync("echo"));
        Assert.Equal(PluginException.Codes.GameNotRunning, e.Code);
    }

    [Fact]
    public async Task ReconnectsToARestartedGameWithNewPortAndToken()
    {
        var first = StartPlugin("t1");
        using var c = NewClient();
        await c.CallAsync("echo");

        first.Dispose();
        await Assert.ThrowsAnyAsync<PluginException>(async () => { for (int i = 0; i < 20; i++) { await c.CallAsync("echo"); await Task.Delay(50); } });

        StartPlugin("t2");
        var res = await c.CallAsync("echo", new JsonObject { ["again"] = true });
        Assert.True((bool)res!["args"]!["again"]!);
    }

    [Fact]
    public async Task LargePayloadsSurvive()
    {
        StartPlugin();
        using var c = NewClient();
        string big = new string('x', 3 * 1024 * 1024);
        var res = await c.CallAsync("echo", new JsonObject { ["big"] = big }, TimeSpan.FromSeconds(20));
        Assert.Equal(big.Length, ((string)res!["args"]!["big"]!).Length);
    }

    [Fact]
    public async Task ConcurrentCallsAreAllAnswered()
    {
        StartPlugin();
        using var c = NewClient();
        var tasks = Enumerable.Range(0, 40).Select(i => c.CallAsync("echo", new JsonObject { ["i"] = i })).ToArray();
        var results = await Task.WhenAll(tasks);
        for (int i = 0; i < results.Length; i++) Assert.Equal(i, (int)results[i]!["args"]!["i"]!);
    }

    [Fact]
    public async Task CoroutineCommandsReturnTheirResult()
    {
        StartPlugin();
        using var c = NewClient();
        var res = await c.CallAsync("sleep");
        Assert.Equal("slept", (string)res!);
    }

    [Fact]
    public async Task BrowserStyleHttpRequestIsDroppedWithoutExecutingAnything()
    {
        var p = StartPlugin();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", p.Port);
        var ns = tcp.GetStream();
        // What a web page's fetch()/WebSocket attempt looks like: an HTTP request, never a hello with the token.
        byte[] http = Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 40\r\n\r\n{\"t\":\"req\",\"id\":1,\"cmd\":\"echo\",\"args\":{}}\n");
        await ns.WriteAsync(http);
        // the plugin answers with one error line and then closes: reading to EOF must terminate
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var all = new MemoryStream();
        await ns.CopyToAsync(all, 4096, cts.Token);
        string reply = Encoding.UTF8.GetString(all.ToArray());
        Assert.Contains("\"t\":\"err\"", reply);
        Assert.True(reply.Contains("BAD_JSON") || reply.Contains("AUTH_FAILED"), reply);
        Assert.DoesNotContain("\"t\":\"res\"", reply);
    }

    [Fact]
    public async Task RequestBeforeHelloIsRejected()
    {
        var p = StartPlugin();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", p.Port);
        var ns = tcp.GetStream();
        await ns.WriteAsync(Encoding.UTF8.GetBytes("{\"t\":\"req\",\"id\":1,\"cmd\":\"echo\",\"args\":{}}\n"));
        var buf = new byte[512];
        int n = await ns.ReadAsync(buf);
        Assert.Contains("AUTH_FAILED", Encoding.UTF8.GetString(buf, 0, n));
    }
}
