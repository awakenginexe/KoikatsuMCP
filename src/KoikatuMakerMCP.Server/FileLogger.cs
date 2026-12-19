using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace KoikatuMakerMCP.Server;

internal static class LogLocation
{
    /// <summary>KKMCP_LOG_DIR, else a "logs" folder next to the executable.</summary>
    public static string Resolve()
    {
        var dir = Environment.GetEnvironmentVariable("KKMCP_LOG_DIR");
        if (string.IsNullOrWhiteSpace(dir)) dir = Path.Combine(AppContext.BaseDirectory, "logs");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"server-{DateTime.Now:yyyyMMdd}.log");
    }
}

/// <summary>Tiny append-only file logger (stdout is reserved for the MCP protocol).</summary>
internal sealed class FileLoggerProvider(string path) : ILoggerProvider
{
    private readonly object gate = new();
    private readonly ConcurrentDictionary<string, FileLogger> loggers = new();

    public ILogger CreateLogger(string categoryName) => loggers.GetOrAdd(categoryName, n => new FileLogger(n, path, gate));
    public void Dispose() { }

    private sealed class FileLogger(string category, string path, object gate) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            string line = $"{DateTime.Now:HH:mm:ss.fff} {logLevel,-11} {category}: {formatter(state, exception)}" +
                          (exception is null ? "" : Environment.NewLine + exception);
            lock (gate)
            {
                try { File.AppendAllText(path, line + Environment.NewLine); }
                catch (IOException) { /* logging must never break the server */ }
            }
        }
    }
}
