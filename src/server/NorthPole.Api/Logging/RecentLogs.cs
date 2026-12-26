using System.Collections.Concurrent;

namespace NorthPole.Api.Logging;

/// <summary>Logger category names for the app's own events, so they can be filtered and tuned in config.</summary>
public static class LogCategories
{
    /// <summary>Admin actions: logins, content and settings changes.</summary>
    public const string Audit = "NorthPole.Audit";
    /// <summary>Parties: created, edition chosen, games and rounds, players joining and leaving.</summary>
    public const string Games = "NorthPole.Games";
    /// <summary>Realtime connections: connects, disconnects, failed hub calls.</summary>
    public const string Connections = "NorthPole.Connections";
    /// <summary>Failed, slow and refused HTTP requests.</summary>
    public const string Http = "NorthPole.Http";
    /// <summary>Errors and connection problems reported by phones and TVs.</summary>
    public const string Client = "NorthPole.Client";
}

public sealed record LogEntry(DateTimeOffset Time, string Level, string Category, string Message, string? Exception);

/// <summary>
/// The most recent interesting log entries, kept in memory for Admin → Logs (lost on restart; the
/// container log has everything). Keeps warnings and errors from anywhere, plus the app's own
/// audit, game, connection and phone events at Information.
/// </summary>
public sealed class RecentLogStore
{
    public const int Capacity = 1000;
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public void Add(LogEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > Capacity && _entries.TryDequeue(out _)) { }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<LogEntry> Snapshot() => _entries.Reverse().ToList();
}

public sealed class RecentLogProvider(RecentLogStore store) : ILoggerProvider
{
    private static readonly string[] Ours = [LogCategories.Audit, LogCategories.Games, LogCategories.Connections, LogCategories.Client];

    public ILogger CreateLogger(string categoryName) => new RecentLogger(store, categoryName, Ours.Any(categoryName.StartsWith));
    public void Dispose() { }

    private sealed class RecentLogger(RecentLogStore store, string category, bool ours) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning || (ours && level >= LogLevel.Information);

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var message = formatter(state, exception);
            if (message.Length > 2000) message = message[..2000] + "…";
            store.Add(new LogEntry(DateTimeOffset.UtcNow, level.ToString(), Short(category), message, Describe(exception)));
        }

        /// <summary>"NorthPole.Audit" → "Audit"; framework categories keep their last segment.</summary>
        private static string Short(string category)
        {
            var i = category.LastIndexOf('.');
            return i < 0 ? category : category[(i + 1)..];
        }

        private static string? Describe(Exception? ex)
        {
            if (ex is null) return null;
            var lines = (ex.StackTrace ?? "").Split('\n').Take(8).Select(l => l.TrimEnd());
            return $"{ex.GetType().Name}: {ex.Message}\n{string.Join('\n', lines)}";
        }
    }
}
