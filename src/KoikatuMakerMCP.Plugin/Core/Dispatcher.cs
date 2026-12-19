using System;
using System.Collections;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Core
{
    /// <summary>Runs coroutines for the dispatcher. In the plugin this wraps MonoBehaviour.StartCoroutine.</summary>
    public interface ICoroutineHost
    {
        object StartRoutine(IEnumerator routine);
        void StopRoutine(object handle);
    }

    public sealed class PendingRequest
    {
        public object Id;
        public string Command;
        public Dictionary<string, object> Args;
        public int TimeoutMs;
        /// <summary>Thread-safe sink for the response line (e.g. Connection.Send).</summary>
        public Action<string> Reply;
        public long EnqueuedMs;
        public volatile bool Canceled;

        internal long StartedMs;
        internal bool Completed;
        internal CommandContext Ctx;
        internal Action<CommandContext> Prepare;
    }

    /// <summary>
    /// Serialises every client command onto the Unity main thread. Strictly one command at a time:
    /// the next one starts only when the previous (possibly multi-frame) command has finished or timed out.
    /// Network threads call <see cref="Enqueue"/>; the plugin calls <see cref="Pump"/> from Update().
    /// </summary>
    public sealed class Dispatcher
    {
        public const int MaxQueue = 64;

        private readonly object gate = new object();
        private readonly Queue<PendingRequest> queue = new Queue<PendingRequest>();
        private readonly CommandRegistry registry;
        private readonly ICoroutineHost host;
        private readonly Func<long> clockMs;
        private readonly Func<CommandInfo, CommandException> precondition;
        private readonly Action<string> log;
        private PendingRequest active;
        private object activeHandle;

        public Dispatcher(CommandRegistry registry, ICoroutineHost host, Func<long> clockMs,
            Func<CommandInfo, CommandException> precondition, Action<string> log)
        {
            this.registry = registry;
            this.host = host;
            this.clockMs = clockMs;
            this.precondition = precondition ?? (c => null);
            this.log = log ?? (s => { });
        }

        public int QueueLength { get { lock (gate) return queue.Count; } }

        public string ActiveCommand { get { var a = active; return a == null ? null : a.Command; } }

        /// <summary>Thread-safe. Returns false (after replying BUSY) when the queue is full.</summary>
        public bool Enqueue(PendingRequest r)
        {
            r.EnqueuedMs = clockMs();
            lock (gate)
            {
                if (queue.Count >= MaxQueue)
                {
                    SafeReply(r, Wire.Err(r.Id, ErrorCodes.Busy, "Too many queued commands (" + MaxQueue + ").", "Wait for earlier commands to finish.", null));
                    return false;
                }
                queue.Enqueue(r);
                return true;
            }
        }

        /// <summary>Main thread only. Starts queued commands and enforces timeouts on the running one.</summary>
        public void Pump(int maxStartsPerFrame)
        {
            long now = clockMs();

            if (active != null)
            {
                if (!active.Completed && active.TimeoutMs > 0 && now - active.StartedMs > active.TimeoutMs)
                    FailActive(new CommandException(ErrorCodes.Timeout,
                        "Command '" + active.Command + "' did not finish within " + active.TimeoutMs + " ms.",
                        "The operation may still have partly applied; re-read the state before retrying."));
                if (active != null) return; // still running
            }

            for (int started = 0; started < maxStartsPerFrame; started++)
            {
                PendingRequest r;
                lock (gate)
                {
                    if (queue.Count == 0) return;
                    r = queue.Dequeue();
                }

                if (r.Canceled)
                {
                    Complete(r, Wire.Err(r.Id, ErrorCodes.Canceled, "Canceled before it started.", null, null));
                    continue;
                }
                if (r.TimeoutMs > 0 && now - r.EnqueuedMs > r.TimeoutMs)
                {
                    Complete(r, Wire.Err(r.Id, ErrorCodes.Timeout, "Command waited " + (now - r.EnqueuedMs) + " ms in the queue and expired.",
                        "The game was busy; retry.", null));
                    continue;
                }

                Execute(r, now);
                if (active != null) return; // a coroutine is now running
            }
        }

        public void Cancel(object id)
        {
            lock (gate)
            {
                foreach (PendingRequest r in queue)
                    if (Equals(r.Id, id)) r.Canceled = true;
            }
            var a = active;
            if (a != null && Equals(a.Id, id) && a.Ctx != null) a.Ctx.Canceled = true;
        }

        private void Execute(PendingRequest r, long now)
        {
            CommandInfo info;
            if (!registry.TryGet(r.Command, out info))
            {
                Complete(r, Wire.Err(r.Id, ErrorCodes.UnknownCommand, "Unknown command: " + r.Command, "Call sys.commands to list commands.", null));
                return;
            }

            CommandException blocked;
            try { blocked = precondition(info); }
            catch (Exception e) { blocked = new CommandException(ErrorCodes.Internal, "Precondition check failed: " + e.Message); }
            if (blocked != null) { Complete(r, ErrLine(r, blocked)); return; }

            var ctx = new CommandContext(r.Command, r.Args, r.TimeoutMs);
            r.Ctx = ctx;
            r.StartedMs = now;

            object ret;
            try
            {
                if (r.Prepare != null) r.Prepare(ctx);
                ret = info.Handler(ctx);
                if (!(ret is IEnumerator)) ctx.Written();
            }
            catch (Exception e) { Complete(r, ErrLine(r, e)); return; }

            var routine = ret as IEnumerator;
            if (routine == null)
            {
                Complete(r, Wire.Ok(r.Id, ret));
                return;
            }

            active = r;
            try
            {
                object handle = host.StartRoutine(Drive(r, routine)); // first step may already finish the command
                if (active == r) activeHandle = handle;
            }
            catch (Exception e) { Complete(r, ErrLine(r, e)); }
        }

        private IEnumerator Drive(PendingRequest r, IEnumerator inner)
        {
            while (true)
            {
                if (r.Completed) yield break; // timed out while suspended
                bool more = false;
                Exception error = null;
                try { more = inner.MoveNext(); }
                catch (Exception e) { error = e; }

                if (error != null) { Complete(r, ErrLine(r, error)); yield break; }
                if (r.Completed) yield break;
                if (!more) break;
                yield return inner.Current;
            }
            try { r.Ctx.Written(); }
            catch (Exception e) { Complete(r, ErrLine(r, e)); yield break; }
            Complete(r, Wire.Ok(r.Id, r.Ctx.Result));
        }

        private void FailActive(CommandException e)
        {
            var r = active;
            if (r == null) return;
            object handle = activeHandle;
            Complete(r, ErrLine(r, e));
            if (handle != null)
            {
                try { host.StopRoutine(handle); } catch (Exception ex) { log("StopRoutine failed: " + ex.Message); }
            }
        }

        private void Complete(PendingRequest r, string line)
        {
            if (r.Completed) return;
            r.Completed = true;
            if (active == r) { active = null; activeHandle = null; }
            SafeReply(r, line);
        }

        private string ErrLine(PendingRequest r, Exception e)
        {
            var ce = e as CommandException;
            if (ce != null) return Wire.Err(r.Id, ce.Code, ce.Message, ce.Hint, ce.Payload);
            log("Command '" + r.Command + "' threw: " + e);
            return Wire.Err(r.Id, ErrorCodes.Internal, e.GetType().Name + ": " + e.Message,
                "Unexpected plugin error; see BepInEx log for the stack trace.", null);
        }

        private void SafeReply(PendingRequest r, string line)
        {
            try { r.Reply(line); }
            catch (Exception e) { log("Reply failed: " + e.Message); }
        }
    }
}
