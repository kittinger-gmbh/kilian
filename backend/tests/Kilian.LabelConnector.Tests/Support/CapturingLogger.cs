using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector.Tests;

/// <summary>One captured log entry.</summary>
internal sealed record LogEntry(LogLevel Level, string Message);

/// <summary>A logger that keeps what it is asked to write, so a test can check the level and the German texts.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<LogEntry> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue(new LogEntry(logLevel, formatter(state, exception)));
}
