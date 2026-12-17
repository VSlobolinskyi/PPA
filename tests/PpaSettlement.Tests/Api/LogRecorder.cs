using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace PpaSettlement.Tests.Api;

/// <summary>A log that keeps every entry, for a test to read: its category, its level and its message.</summary>
public sealed class LogRecorder : ILoggerProvider
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new Recorder(categoryName, _entries);

    /// <summary>
    /// Whether an entry matching <paramref name="match"/> is logged within five seconds: for an entry written after the
    /// response, such as a shared load's failure that no request waits for any more.
    /// </summary>
    public async Task<bool> WaitForAsync(Func<LogEntry, bool> match, CancellationToken cancellationToken)
    {
        for (var waited = 0; waited < 50; waited++)
        {
            if (Entries.Any(match))
            {
                return true;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
        return Entries.Any(match);
    }

    public void Dispose()
    {
    }

    private sealed class Recorder(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception)));
    }
}

public sealed record LogEntry(string Category, LogLevel Level, string Message);
