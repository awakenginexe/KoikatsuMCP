using System.Collections;
using KoikatuMakerMCP.Core;
using Xunit;

namespace KoikatuMakerMCP.Tests;

/// <summary>Stands in for Unity's coroutine runner: runs to the first yield immediately, then one step per Tick().</summary>
internal sealed class ManualHost : ICoroutineHost
{
    private sealed class Handle { public IEnumerator Routine = null!; public bool Stopped; public bool Done; }
    private readonly List<Handle> handles = new();
    public int Stopped;

    public object StartRoutine(IEnumerator routine)
    {
        var h = new Handle { Routine = routine };
        handles.Add(h);
        h.Done = !routine.MoveNext();
        return h;
    }

    public void StopRoutine(object handle) { ((Handle)handle).Stopped = true; Stopped++; }

    public void Tick()
    {
        foreach (var h in handles.ToArray())
            if (!h.Done && !h.Stopped) h.Done = !h.Routine.MoveNext();
    }
}

public class DispatcherTests
{
    private readonly CommandRegistry registry = new();
    private readonly ManualHost host = new();
    private long now;
    private readonly Dispatcher dispatcher;
    private readonly List<string> replies = new();
    private bool makerReady;

    public DispatcherTests()
    {
        dispatcher = new Dispatcher(registry, host, () => now,
            info => info.RequiresMaker && !makerReady ? new CommandException(ErrorCodes.NotInMaker, "no maker", "open it") : null,
            null);

        registry.Register("echo", "echo", "{}", false, ctx => new Dictionary<string, object> { ["v"] = ctx.Str("v") });
        registry.Register("boom", "throws", "{}", false, ctx => throw new InvalidOperationException("kaput"));
        registry.Register("bad", "coded error", "{}", false, ctx => throw new CommandException(ErrorCodes.BadArgs, "nope", "try again"));
        registry.Register("needs_maker", "gated", "{}", true, ctx => "ok");
        registry.Register("slow", "multi-frame", "{}", false, ctx => Slow(ctx, 3));
        registry.Register("forever", "never finishes", "{}", false, ctx => Forever());
    }

    private static IEnumerator Slow(CommandContext ctx, int frames)
    {
        for (int i = 0; i < frames; i++) yield return null;
        ctx.Result = "slow-done";
    }

    private static IEnumerator Forever() { while (true) yield return null; }

    private PendingRequest Req(object id, string cmd, int timeoutMs = 1000, Dictionary<string, object>? args = null)
    {
        var r = new PendingRequest { Id = id, Command = cmd, TimeoutMs = timeoutMs, Args = args ?? new(), Reply = replies.Add };
        dispatcher.Enqueue(r);
        return r;
    }

    private Dictionary<string, object> Reply(int index) => (Dictionary<string, object>)Json.Parse(replies[index]);

    [Fact]
    public void PreconditionsRunAtDispatchAndOnlySuccessfulCommandsAdvanceObservations()
    {
        int accepted = 0;
        bool stale = false;
        Action<CommandContext> guard = ctx =>
        {
            if (stale) throw new CommandException(ErrorCodes.Conflict, "stale");
            ctx.Succeeded = () => accepted++;
        };
        Req(1L, "slow").Prepare = guard;
        Req(2L, "echo").Prepare = guard;
        dispatcher.Pump(4);
        Assert.Equal(0, accepted);
        stale = true;
        for (int i = 0; i < 3; i++) host.Tick();
        dispatcher.Pump(4);
        Assert.Equal(1, accepted);
        Assert.Equal(ErrorCodes.Conflict, ((Dictionary<string, object>)Reply(1)["error"])["code"]);
        stale = false;
        Req(3L, "bad").Prepare = guard;
        Req(4L, "echo").Prepare = guard;
        dispatcher.Pump(4);
        Assert.Equal(2, accepted);
    }

    [Fact]
    public void SyncCommandRepliesWithResult()
    {
        Req(1L, "echo", args: new() { ["v"] = "hi" });
        dispatcher.Pump(4);
        var r = Reply(0);
        Assert.Equal(true, r["ok"]);
        Assert.Equal(1L, r["id"]);
        Assert.Equal("hi", ((Dictionary<string, object>)r["result"])["v"]);
    }

    [Fact]
    public void HandlerExceptionsBecomeStructuredErrors()
    {
        Req(1L, "boom");
        Req(2L, "bad");
        dispatcher.Pump(4);
        var e1 = (Dictionary<string, object>)Reply(0)["error"];
        Assert.Equal(ErrorCodes.Internal, e1["code"]);
        Assert.Contains("kaput", (string)e1["message"]);
        var e2 = (Dictionary<string, object>)Reply(1)["error"];
        Assert.Equal(ErrorCodes.BadArgs, e2["code"]);
        Assert.Equal("try again", e2["hint"]);
    }

    [Fact]
    public void UnknownCommandIsReported()
    {
        Req(1L, "nope.nope");
        dispatcher.Pump(4);
        Assert.Equal(ErrorCodes.UnknownCommand, ((Dictionary<string, object>)Reply(0)["error"])["code"]);
    }

    [Fact]
    public void PreconditionBlocksMakerCommandsUntilReady()
    {
        Req(1L, "needs_maker");
        dispatcher.Pump(4);
        Assert.Equal(ErrorCodes.NotInMaker, ((Dictionary<string, object>)Reply(0)["error"])["code"]);

        makerReady = true;
        Req(2L, "needs_maker");
        dispatcher.Pump(4);
        Assert.Equal("ok", Reply(1)["result"]);
    }

    [Fact]
    public void CoroutineCommandsFinishOverFramesAndBlockLaterOnes()
    {
        Req(1L, "slow");
        Req(2L, "echo", args: new() { ["v"] = "after" });
        dispatcher.Pump(4);
        Assert.Empty(replies);            // slow is running; echo must wait
        for (int i = 0; i < 2; i++) { host.Tick(); dispatcher.Pump(4); }
        Assert.Empty(replies);
        host.Tick(); dispatcher.Pump(4);  // 3rd frame completes slow, then echo starts in the same pump
        Assert.Equal(2, replies.Count);
        Assert.Equal(1L, Reply(0)["id"]);
        Assert.Equal("slow-done", Reply(0)["result"]);
        Assert.Equal(2L, Reply(1)["id"]);
    }

    [Fact]
    public void RunawayCoroutineTimesOutAndFreesTheQueue()
    {
        Req(1L, "forever", timeoutMs: 500);
        Req(2L, "echo", timeoutMs: 5000, args: new() { ["v"] = "next" });
        dispatcher.Pump(4);
        now += 600;
        dispatcher.Pump(4);
        Assert.Equal(ErrorCodes.Timeout, ((Dictionary<string, object>)Reply(0)["error"])["code"]);
        Assert.Equal(1, host.Stopped);
        host.Tick();
        dispatcher.Pump(4);
        Assert.Equal("next", ((Dictionary<string, object>)Reply(1)["result"])["v"]);
    }

    [Fact]
    public void RequestsExpireInTheQueue()
    {
        Req(1L, "echo", timeoutMs: 100);
        now += 500;
        dispatcher.Pump(4);
        Assert.Equal(ErrorCodes.Timeout, ((Dictionary<string, object>)Reply(0)["error"])["code"]);
    }

    [Fact]
    public void QueueOverflowRepliesBusy()
    {
        for (int i = 0; i < Dispatcher.MaxQueue; i++) Req((long)i, "echo");
        Req(999L, "echo");
        Assert.Single(replies);
        Assert.Equal(ErrorCodes.Busy, ((Dictionary<string, object>)Reply(0)["error"])["code"]);
    }

    [Fact]
    public void QueuedRequestCanBeCanceled()
    {
        Req(1L, "slow");
        Req(2L, "echo");
        dispatcher.Pump(4);
        dispatcher.Cancel(2L);
        for (int i = 0; i < 3; i++) { host.Tick(); dispatcher.Pump(4); }
        Assert.Equal(2, replies.Count);
        Assert.Equal(ErrorCodes.Canceled, ((Dictionary<string, object>)Reply(1)["error"])["code"]);
    }
}
