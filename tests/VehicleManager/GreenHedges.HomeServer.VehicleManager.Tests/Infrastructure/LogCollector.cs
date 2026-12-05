using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

/// <summary>
/// Keeps the test host's log entries from the app's own code (Information and up; the rest stays at Warning), so page
/// tests can check what's logged. Shared by a test class's tests: look for the test's own user id.
/// </summary>
public sealed class LogCollector : ILoggerProvider
{
    public sealed record Entry(LogLevel Level, string Category, string Message);

    private readonly ConcurrentQueue<Entry> _entries = new();

    public IReadOnlyList<Entry> Entries => [.. _entries];

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    private sealed class Logger(LogCollector collector, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            collector._entries.Enqueue(new Entry(logLevel, category, formatter(state, exception)));
    }
}
