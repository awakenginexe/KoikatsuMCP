using System;
using System.Collections.Generic;
using System.Globalization;

namespace KoikatuMakerMCP.Core
{
    /// <summary>
    /// Arguments + result slot for one command invocation. Handlers run on the Unity main thread.
    /// A handler may return a plain result object, or an IEnumerator (Unity coroutine) that sets <see cref="Result"/> before finishing.
    /// </summary>
    public sealed class CommandContext
    {
        public readonly string Command;
        public readonly Dictionary<string, object> Args;
        public readonly int TimeoutMs;
        public object Result;
        public volatile bool Canceled;
        internal Action Recheck { get; set; }
        internal Action Succeeded { get; set; }

        // Record a write before yielding to UI events during the render/physics settle frames.
        internal void Written()
        {
            if (Succeeded == null) return;
            Succeeded();
            Succeeded = null;
        }

        public CommandContext(string command, Dictionary<string, object> args, int timeoutMs)
        {
            Command = command;
            Args = args ?? new Dictionary<string, object>();
            TimeoutMs = timeoutMs;
        }

        public bool Has(string key)
        {
            object v;
            return Args.TryGetValue(key, out v) && v != null;
        }

        public string Str(string key, string def = null)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) return def;
            var s = v as string;
            if (s == null) throw Bad(key, "a string");
            return s;
        }

        public string ReqStr(string key)
        {
            string s = Str(key, null);
            if (string.IsNullOrEmpty(s)) throw Bad(key, "a non-empty string (required)");
            return s;
        }

        public bool Bool(string key, bool def = false)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            throw Bad(key, "true or false");
        }

        public double Dbl(string key, double def = 0)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) return def;
            return ToDouble(key, v);
        }

        public double ReqDbl(string key)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) throw Bad(key, "a number (required)");
            return ToDouble(key, v);
        }

        public int Int(string key, int def = 0)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) return def;
            return ToInt(key, v);
        }

        public int ReqInt(string key)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) throw Bad(key, "an integer (required)");
            return ToInt(key, v);
        }

        public List<object> List(string key)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) return null;
            var l = v as List<object>;
            if (l == null) throw Bad(key, "an array");
            return l;
        }

        public Dictionary<string, object> Obj(string key)
        {
            object v;
            if (!Args.TryGetValue(key, out v) || v == null) return null;
            var d = v as Dictionary<string, object>;
            if (d == null) throw Bad(key, "an object");
            return d;
        }

        public static double ToDouble(string what, object v)
        {
            if (v is long) return (long)v;
            if (v is double) return (double)v;
            if (v is int) return (int)v;
            if (v is float) return (float)v;
            throw Bad(what, "a number");
        }

        public static int ToInt(string what, object v)
        {
            if (v is long && (long)v >= int.MinValue && (long)v <= int.MaxValue) return (int)(long)v;
            if (v is int) return (int)v;
            if (v is double)
            {
                double d = (double)v;
                if (d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue) return (int)d;
            }
            throw Bad(what, "an integer");
        }

        private static CommandException Bad(string key, string expected)
        {
            return new CommandException(ErrorCodes.BadArgs,
                string.Format(CultureInfo.InvariantCulture, "Argument '{0}' must be {1}.", key, expected));
        }
    }

    public delegate object CommandHandler(CommandContext ctx);

    public sealed class CommandInfo
    {
        public string Name;
        public string Description;
        public string ArgsHelp;
        /// <summary>True when the command needs a ready Chara Maker (checked before the handler runs).</summary>
        public bool RequiresMaker;
        public CommandHandler Handler;
    }

    public sealed class CommandRegistry
    {
        private readonly Dictionary<string, CommandInfo> map = new Dictionary<string, CommandInfo>(StringComparer.Ordinal);
        private readonly List<string> order = new List<string>();

        public void Register(string name, string description, string argsHelp, bool requiresMaker, CommandHandler handler)
        {
            if (map.ContainsKey(name)) throw new InvalidOperationException("Duplicate command: " + name);
            map[name] = new CommandInfo { Name = name, Description = description, ArgsHelp = argsHelp, RequiresMaker = requiresMaker, Handler = handler };
            order.Add(name);
        }

        public bool TryGet(string name, out CommandInfo info)
        {
            return map.TryGetValue(name ?? string.Empty, out info);
        }

        public IEnumerable<CommandInfo> All()
        {
            foreach (string n in order) yield return map[n];
        }
    }
}
