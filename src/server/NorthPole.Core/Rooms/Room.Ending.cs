using NorthPole.Core.Editions;

namespace NorthPole.Core.Rooms;

/// <summary>How a party ends: a ranked podium, or an award for everyone (#247).</summary>
public enum Ending { Podium, Everyone }

/// <summary>
/// The no-losers way to play (#247), chosen by the host in the lobby. Games score as usual underneath,
/// but no view carries totals, ranks or standings, the surprises that work off the standings stay off,
/// and the party ends with a distinct award for every player instead of a podium. It's saved without
/// ranks, so it never counts as a win, a podium, a Hall of Fame entry or a defending champion's title.
/// </summary>
public sealed partial class Room
{
    public Ending Ending { get; private set; } = Ending.Podium;

    /// <summary>Totals, ranks and standings stay out of every view (they're still kept, for game records).</summary>
    public bool ScoresHidden => Ending == Ending.Everyone;

    /// <summary>
    /// One distinct award each: the guest of honor's, then the usual superlatives (each to whoever earned it
    /// most, one per player, never the gift-auction dud), then a cheer from the edition's list for everyone else.
    /// </summary>
    private List<PartyAward> AwardsForEveryone()
    {
        var given = new Dictionary<Guid, PartyAward>();
        if (Guest is { } guest) given[guest.Id] = Superlative("guest", guest);
        foreach (var rule in AwardRules.Where(r => r.Id != "dud"))
        {
            var best = _players
                .Where(p => !given.ContainsKey(p.Id) && _tally.ContainsKey(p.Id))
                .Select(p => (p, score: rule.Reasons.Sum(r => _tally[p.Id].TryGetValue(r, out var v) ? (rule.ByPoints ? v.Points : v.Count) : 0)))
                .Where(x => x.score > 0)
                .OrderByDescending(x => x.score).ThenBy(x => x.p.JoinOrder)
                .FirstOrDefault();
            if (best.p is not null) given[best.p.Id] = Superlative(rule.Id, best.p);
        }
        var cheers = Edition.Cheers.Count > 0 ? Edition.Cheers : EditionCatalog.Shared.Default.Cheers;
        var used = given.Values.Select(a => a.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pool = cheers.Where(c => !used.Contains(c.Title)).OrderBy(_ => _random.Next()).ToList();
        foreach (var p in _players.OrderBy(p => p.JoinOrder).Where(p => !given.ContainsKey(p.Id)))
        {
            if (pool.Count == 0) break; // the catalog guarantees one cheer per seat, so this never happens
            var c = pool[0];
            pool.RemoveAt(0);
            given[p.Id] = new PartyAward(c.Icon, c.Title, c.Why, p);
        }
        return _players.OrderBy(p => p.JoinOrder).Where(p => given.ContainsKey(p.Id)).Select(p => given[p.Id]).ToList();
    }
}
