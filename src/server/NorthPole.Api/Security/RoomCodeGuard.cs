using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace NorthPole.Api.Security;

/// <summary>
/// Stops room codes being guessed through /api/rooms/{code}. Only wrong codes count: phones on the
/// join page check their party every few seconds, and ten of them can share one address.
/// </summary>
public sealed class RoomCodeGuard(TimeProvider time)
{
    public const int MaxWrongPerMinute = 60;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, (int Count, DateTimeOffset Start)> _wrong = new();
    private long _prunedAt = time.GetUtcNow().UtcTicks;

    /// <summary>
    /// Call before looking a code up; false = refuse, whether or not it's right. Counts it as wrong
    /// until <see cref="WasRight"/>, so guesses sent all at once can't slip past the limit.
    /// </summary>
    public bool TryLookup(string client)
    {
        var now = time.GetUtcNow();
        Prune(now);
        var allowed = false;
        _wrong.AddOrUpdate(client,
            _ => { allowed = true; return (1, now); },
            (_, w) =>
            {
                if (now - w.Start >= Window) { allowed = true; return (1, now); }
                allowed = w.Count < MaxWrongPerMinute;
                return allowed ? (w.Count + 1, w.Start) : w;
            });
        return allowed;
    }

    /// <summary>The code was right: it doesn't count.</summary>
    public void WasRight(string client)
    {
        while (_wrong.TryGetValue(client, out var w) && w.Count > 0)
            if (_wrong.TryUpdate(client, (w.Count - 1, w.Start), w)) return;
    }

    /// <summary>Forgets finished windows, once a minute, so the list can't grow forever.</summary>
    private void Prune(DateTimeOffset now)
    {
        var last = Interlocked.Read(ref _prunedAt);
        if (now.UtcTicks - last < Window.Ticks || Interlocked.CompareExchange(ref _prunedAt, now.UtcTicks, last) != last) return;
        foreach (var entry in _wrong)
            if (now - entry.Value.Start >= Window) _wrong.TryRemove(entry);
    }
}

/// <summary>Who a request counts against in every limit.</summary>
public static class ClientAddress
{
    /// <summary>
    /// The IPv4 address, or the IPv6 network (/64): one home or phone has a whole /64 to itself, so
    /// counting single IPv6 addresses would limit nobody.
    /// </summary>
    public static string Key(HttpContext? http)
    {
        if (http?.Connection.RemoteIpAddress is not { } ip) return "unknown";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
