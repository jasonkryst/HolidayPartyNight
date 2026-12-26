using System.Threading.Channels;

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
/// The queue between logging and the database. Logging never waits on it: if the database is down
/// for long enough to fill it, the oldest unsaved entries are dropped (and counted).
/// </summary>
public sealed class LogQueue
{
    public const int Capacity = 50_000;
    private readonly Channel<LogEntry> _channel = Channel.CreateBounded<LogEntry>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
        _ => Interlocked.Increment(ref _dropped));
    private static long _dropped;

    /// <summary>Set while the writer saves, so database log lines about that save don't loop back in.</summary>
    internal static readonly AsyncLocal<bool> Saving = new();

    public static long Dropped => Interlocked.Read(ref _dropped);
    public ChannelReader<LogEntry> Reader => _channel.Reader;
    public void Add(LogEntry entry) => _channel.Writer.TryWrite(entry);
}

/// <summary>
/// Feeds stored logs (Admin → Logs, export): warnings and errors from anywhere, plus the app's own
/// audit, game, connection and phone events at Information. Debug detail stays in the console only.
/// </summary>
public sealed class StoredLogProvider(LogQueue queue) : ILoggerProvider
{
    private static readonly string[] Ours = [LogCategories.Audit, LogCategories.Games, LogCategories.Connections, LogCategories.Client];

    public ILogger CreateLogger(string categoryName) => new StoredLogger(queue, categoryName, Ours.Any(categoryName.StartsWith));
    public void Dispose() { }

    private sealed class StoredLogger(LogQueue queue, string category, bool ours) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning || (ours && level >= LogLevel.Information);

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level) || LogQueue.Saving.Value) return;
            queue.Add(new LogEntry(DateTimeOffset.UtcNow, level.ToString(), Short(category), Cap(formatter(state, exception)), Describe(exception)));
        }

        /// <summary>"NorthPole.Audit" → "Audit"; framework categories keep their last segment.</summary>
        private static string Short(string category)
        {
            var i = category.LastIndexOf('.');
            return i < 0 ? category : category[(i + 1)..];
        }

        private static string Cap(string s) => s.Length <= 3900 ? s : s[..3900] + "…";

        private static string? Describe(Exception? ex)
        {
            if (ex is null) return null;
            var lines = (ex.StackTrace ?? "").Split('\n').Take(12).Select(l => l.TrimEnd());
            return Cap($"{ex.GetType().Name}: {ex.Message}\n{string.Join('\n', lines)}");
        }
    }
}
