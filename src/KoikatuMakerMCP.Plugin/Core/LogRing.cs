using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Logging;

namespace KoikatuMakerMCP.Core
{
    /// <summary>In-memory ring of recent BepInEx log lines so a remote client can diagnose without reading files.</summary>
    public sealed class LogRing : ILogListener
    {
        private readonly object gate = new object();
        private readonly LinkedList<string> lines = new LinkedList<string>();
        private readonly int capacity;

        public LogRing(int capacity) { this.capacity = capacity; }

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (eventArgs.Level == LogLevel.Debug && eventArgs.Source.SourceName != "KoikatuMakerMCP") return;
            string line = string.Format(CultureInfo.InvariantCulture, "[{0}:{1}] {2}", eventArgs.Level, eventArgs.Source.SourceName, eventArgs.Data);
            lock (gate)
            {
                lines.AddLast(line);
                while (lines.Count > capacity) lines.RemoveFirst();
            }
        }

        public List<string> Tail(int count, string contains)
        {
            var result = new List<string>();
            lock (gate)
            {
                for (var n = lines.Last; n != null && result.Count < count; n = n.Previous)
                    if (string.IsNullOrEmpty(contains) || n.Value.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                        result.Add(n.Value);
            }
            result.Reverse();
            return result;
        }

        public void Dispose() { }
    }
}
