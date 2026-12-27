using NorthPole.Core.Content;

namespace NorthPole.Core.Rooms;

/// <summary>
/// What players saw at their recent parties, so tonight's questions are new to everyone here.
/// Loaded from the party history when a phone's profile is linked; never saved with the room.
/// </summary>
public sealed partial class Room
{
    /// <summary>How many of each player's past parties count.</summary>
    public const int RecentParties = 3;

    private readonly Dictionary<Guid, HashSet<Guid>> _seenBefore = [];

    /// <summary>Sets the content a player saw at their recent parties. Ignored if they've left.</summary>
    public void SetSeenBefore(Guid playerId, IEnumerable<Guid> contentIds)
    {
        lock (_sync)
        {
            if (_players.Any(p => p.Id == playerId)) _seenBefore[playerId] = contentIds.ToHashSet();
        }
    }

    /// <summary>
    /// Picks from the candidates: content nobody here saw recently, then the occasion's own, then at
    /// random. When there isn't enough new content, what the fewest players saw comes next, so a
    /// round is never short.
    /// </summary>
    private List<ContentItem> Pick(IEnumerable<ContentItem> candidates, int count) => candidates
        .Select(i => (Item: i, SeenBy: _players.Count(p => _seenBefore.TryGetValue(p.Id, out var seen) && seen.Contains(i.Id))))
        .OrderBy(x => x.SeenBy)
        .ThenByDescending(x => x.Item.IsFor(Occasion))
        .ThenBy(_ => _random.Next())
        .Take(count)
        .Select(x => x.Item)
        .ToList();
}
