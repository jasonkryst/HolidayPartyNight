using Microsoft.EntityFrameworkCore;
using NorthPole.Core.Rooms;
using NorthPole.Data;

namespace NorthPole.Api.Persistence;

/// <summary>
/// Finds the defending champion for a party (#240). For each edition, the family's last party is the
/// most recent one that finished before this room opened (so not tonight's earlier games) and that at
/// least <see cref="SameFamily"/> of tonight's phones played. Its winner is the champion, but only if
/// they're here tonight; an older party never stands in.
/// </summary>
public static class DefendingChampion
{
    /// <summary>Tonight's phones that must have played a past party for it to be "the same family".</summary>
    public const int SameFamily = 2;
    /// <summary>Recent candidate parties looked at; enough for every edition a family plays.</summary>
    public const int Candidates = 50;

    public sealed record PastParty(Guid Id, string Edition, DateTimeOffset EndedAt);
    public sealed record PastSeat(Guid GameId, Guid ProfileId, int? Rank);

    /// <summary>The rule, without the database: champions for tonight's profiles, at most one per edition.</summary>
    public static IReadOnlyList<Champion> Find(IReadOnlyCollection<Guid> tonight, IEnumerable<PastParty> parties, IEnumerable<PastSeat> seats)
    {
        var here = tonight.ToHashSet();
        var bySeat = seats.GroupBy(s => s.GameId).ToDictionary(g => g.Key, g => g.ToList());
        var found = new List<Champion>();
        foreach (var edition in parties.GroupBy(p => p.Edition, StringComparer.OrdinalIgnoreCase))
        {
            var last = edition
                .Where(p => bySeat.TryGetValue(p.Id, out var s) && s.Select(x => x.ProfileId).Distinct().Count(here.Contains) >= SameFamily)
                .OrderByDescending(p => p.EndedAt)
                .FirstOrDefault();
            if (last is null) continue;
            // The winner is the one profile ranked first; a tie at the top has no single champion.
            var winners = bySeat[last.Id].Where(s => s.Rank == 1).Select(s => s.ProfileId).Distinct().ToList();
            if (winners.Count == 1 && here.Contains(winners[0])) found.Add(new Champion(last.Edition, winners[0], last.EndedAt));
        }
        return found;
    }

    /// <summary>Looks the champions up for a room and hands them over. Runs on the write queue, off the game loop.</summary>
    public static async Task LoadAsync(AppDbContext db, Room room, CancellationToken ct = default)
    {
        var tonight = room.ProfileIds();
        if (tonight.Count < SameFamily) { room.SetChampions([]); return; }
        var opened = room.CreatedAt;
        var parties = await db.Games.AsNoTracking()
            .Where(g => g.Status == "finished" && g.Ending != "everyone" && g.EndedAt != null && g.EndedAt < opened
                && g.Players.Count(p => p.ProfileId != null && tonight.Contains(p.ProfileId.Value)) >= SameFamily)
            .OrderByDescending(g => g.EndedAt)
            .Take(Candidates)
            .Select(g => new PastParty(g.Id, g.Edition, g.EndedAt!.Value))
            .ToListAsync(ct);
        var ids = parties.Select(p => p.Id).ToList();
        var seats = await db.GamePlayers.AsNoTracking()
            .Where(p => p.ProfileId != null && ids.Contains(p.GameId))
            .Select(p => new PastSeat(p.GameId, p.ProfileId!.Value, p.Rank))
            .ToListAsync(ct);
        room.SetChampions(Find(tonight, parties, seats));
    }
}
