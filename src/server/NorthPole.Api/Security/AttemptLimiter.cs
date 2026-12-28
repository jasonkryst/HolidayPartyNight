using System.Collections.Concurrent;

namespace NorthPole.Api.Security;

/// <summary>So many tries in a window that starts with the first one. In memory, so a restart clears it.</summary>
public abstract class AttemptLimiter<TKey>(TimeProvider time, int max, TimeSpan window) where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey, (int Count, DateTimeOffset Start)> _tries = new();
    private long _prunedAt = time.GetUtcNow().UtcTicks;

    /// <summary>Counts a try before it's checked, so tries sent all at once can't slip past. False = refuse.</summary>
    public bool TryStart(TKey key)
    {
        var now = time.GetUtcNow();
        Prune(now);
        var allowed = false;
        _tries.AddOrUpdate(key,
            _ => { allowed = true; return (1, now); },
            (_, t) =>
            {
                if (now - t.Start >= window) { allowed = true; return (1, now); }
                allowed = t.Count < max;
                return allowed ? (t.Count + 1, t.Start) : t;
            });
        return allowed;
    }

    /// <summary>A try worked: start counting afresh.</summary>
    public void Clear(TKey key) => _tries.TryRemove(key, out _);

    /// <summary>How many keys are being counted.</summary>
    public int Tracked => _tries.Count;

    /// <summary>Forgets finished windows, at most once a minute, so made-up keys can't pile up forever.</summary>
    private void Prune(DateTimeOffset now)
    {
        var last = Interlocked.Read(ref _prunedAt);
        if (now.UtcTicks - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref _prunedAt, now.UtcTicks, last) != last) return;
        foreach (var entry in _tries)
            if (now - entry.Value.Start >= window) _tries.TryRemove(entry);
    }
}
