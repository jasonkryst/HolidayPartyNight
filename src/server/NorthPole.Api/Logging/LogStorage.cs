using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NorthPole.Data;
using NorthPole.Data.Entities;

namespace NorthPole.Api.Logging;

/// <summary>How much stored logging to keep. 0 means no limit; the default keeps everything forever.</summary>
public sealed record LogRetention(int Days = 0, int MaxEntries = 0)
{
    public const int MaxDays = 36_500;
    public const int MaxEntriesLimit = 100_000_000;
    [System.Text.Json.Serialization.JsonIgnore] public bool KeepsEverything => Days == 0 && MaxEntries == 0;

    public string? Validate() =>
        Days is < 0 or > MaxDays ? $"Days must be 0 (forever) to {MaxDays}."
        : MaxEntries is < 0 or > MaxEntriesLimit ? $"Entries must be 0 (no limit) to {MaxEntriesLimit:N0}."
        : MaxEntries is > 0 and < 1000 ? "Keep at least 1,000 entries (or 0 for no limit)."
        : null;
}

/// <summary>The log retention setting, stored in the settings table.</summary>
public sealed class LogRetentionStore(IServiceScopeFactory scopes)
{
    public const string SettingKey = "log-retention";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private volatile LogRetention _current = new();

    public LogRetention Current => _current;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        _current = row is null ? new() : JsonSerializer.Deserialize<LogRetention>(row.Value, Json) ?? new();
    }

    public async Task SetAsync(LogRetention value, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var json = JsonSerializer.Serialize(value, Json);
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (row is null) db.Settings.Add(new AppSetting { Key = SettingKey, Value = json });
        else { row.Value = json; row.UpdatedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync(ct);
        _current = value;
    }
}

/// <summary>
/// Saves queued log entries to the database in batches, and applies the retention setting
/// once an hour (and right after it changes).
/// </summary>
public sealed class LogWriter(LogQueue queue, LogRetentionStore retention, IServiceScopeFactory scopes) : BackgroundService
{
    private const int BatchSize = 500;
    private static readonly TimeSpan CleanupEvery = TimeSpan.FromHours(1);
    private readonly SemaphoreSlim _cleanupNow = new(0);
    private DateTimeOffset _nextCleanup = DateTimeOffset.UtcNow.AddMinutes(1);

    /// <summary>Apply retention now (after an admin changes it).</summary>
    public void CleanupSoon() => _cleanupNow.Release();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        LogQueue.Saving.Value = true; // nothing this task logs (EF, Npgsql) is fed back into the queue
        var batch = new List<LogEntry>(BatchSize);
        // One pending wait of each kind at a time, so no wake-up signal is ever swallowed by a stale waiter.
        Task<bool>? entries = null;
        Task? cleanup = null;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                entries ??= queue.Reader.WaitToReadAsync(stop).AsTask();
                cleanup ??= _cleanupNow.WaitAsync(stop);
                await Task.WhenAny(entries, cleanup, Task.Delay(TimeSpan.FromSeconds(30), stop));
                if (entries.IsCompleted) entries = null;
                if (cleanup.IsCompleted) { cleanup = null; _nextCleanup = DateTimeOffset.MinValue; }

                await Task.Delay(TimeSpan.FromSeconds(1), stop); // let a burst collect into one batch
                while (queue.Reader.TryRead(out var e))
                {
                    batch.Add(e);
                    if (batch.Count == BatchSize) { await SaveAsync(batch, stop); batch.Clear(); }
                }
                if (batch.Count > 0) { await SaveAsync(batch, stop); batch.Clear(); }

                if (DateTimeOffset.UtcNow >= _nextCleanup)
                {
                    await CleanupAsync(stop);
                    _nextCleanup = DateTimeOffset.UtcNow + CleanupEvery;
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                // The database is unreachable: say so on the console (not through logging, which would loop),
                // keep the entries we hold, and try again shortly.
                Console.Error.WriteLine($"Log storage: couldn't save {batch.Count} entries ({ex.GetType().Name}: {ex.Message}); retrying.");
                if (batch.Count > LogQueue.Capacity) batch.RemoveRange(0, batch.Count - LogQueue.Capacity);
                try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (OperationCanceledException) { }
            }
        }
        // Shutting down: save what's left, briefly.
        while (queue.Reader.TryRead(out var e)) batch.Add(e);
        if (batch.Count > 0)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await SaveAsync(batch, cts.Token); } catch { /* shutting down */ }
        }
    }

    private async Task SaveAsync(List<LogEntry> batch, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Logs.AddRange(batch.Select(e => new LogRecord { Time = e.Time, Level = e.Level, Category = e.Category, Message = e.Message, Exception = e.Exception }));
        await db.SaveChangesAsync(ct);
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        var r = retention.Current;
        if (r.KeepsEverything) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var removed = 0;
        if (r.Days > 0)
        {
            var cutoff = DateTimeOffset.UtcNow.AddDays(-r.Days);
            removed += await db.Logs.Where(l => l.Time < cutoff).ExecuteDeleteAsync(ct);
        }
        if (r.MaxEntries > 0)
        {
            // Ids only grow, so "keep the newest N" is "delete below the Nth-newest id".
            var floor = await db.Logs.OrderByDescending(l => l.Id).Skip(r.MaxEntries - 1).Select(l => (long?)l.Id).FirstOrDefaultAsync(ct);
            if (floor is { } id) removed += await db.Logs.Where(l => l.Id < id).ExecuteDeleteAsync(ct);
        }
        if (removed > 0) Console.WriteLine($"Log storage: retention removed {removed} old entries.");
    }
}
