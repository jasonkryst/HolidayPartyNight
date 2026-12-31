using Microsoft.EntityFrameworkCore;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Data;

namespace NorthPole.Api.Persistence;

/// <summary>
/// One player's record across every finished party. Everything comes from parties they were at, ranks
/// included, so it says nothing about anyone they haven't played with, and names no one.
/// </summary>
public static class PlayerRecord
{
    /// <summary>Plays of a game before someone is ranked at it: one lucky round doesn't top the list.</summary>
    public const int PlaysToRank = 3;
    public const int RecentParties = 10;

    /// <param name="Everyone">A no-losers party (#247): nobody has a place, and everyone stayed for the record's purposes.</param>
    public sealed record Party(Guid Id, string Edition, DateTimeOffset? EndedAt, bool Everyone = false);
    /// <param name="Rank">Final placing. Null for someone who left before the end.</param>
    /// <param name="Name">What they called themselves at that party (for its certificate, #239).</param>
    public sealed record Seat(Guid GameId, Guid PlayerId, Guid ProfileId, int Score, int? Rank, DateTimeOffset JoinedAt, string? Name = null);
    /// <summary>An award given to a seat at a party's end (#239).</summary>
    public sealed record SeatAward(Guid GameId, Guid PlayerId, string Icon, string Title, string Why);
    public sealed record AwardLine(string Icon, string Title, string Why);
    public sealed record Round(Guid GameId, int Index, string GameType, DateTimeOffset StartedAt);
    public sealed record RoundPoints(Guid GameId, Guid PlayerId, int Round, string GameType, int Points);

    public sealed record View(int Parties, int Wins = 0, int Podiums = 0, int Points = 0, int BestScore = 0, GameLine? BestGame = null,
        IReadOnlyList<GameLine>? Games = null, IReadOnlyList<EditionLine>? Editions = null, IReadOnlyList<RecentLine>? Recent = null);
    /// <param name="Rank">Place by average among the players they've been at parties with; null until there's enough to compare.</param>
    /// <param name="Of">How many players are ranked at this game.</param>
    public sealed record GameLine(string Id, string Name, string Icon, int Plays, int Average, int Best, int? Rank, int? Of);
    public sealed record EditionLine(string Id, string Name, string Emoji, int Parties, int Wins, int BestScore);
    /// <param name="Name">Their name at that party, and <paramref name="Awards"/> what they won there: enough to print a certificate (#239).</param>
    public sealed record RecentLine(DateTimeOffset? EndedAt, string Edition, string Emoji, int? Rank, int Score, TopMoment? Top, bool Everyone = false,
        string? Name = null, IReadOnlyList<AwardLine>? Awards = null);
    public sealed record TopMoment(string Name, string Icon, int Points);

    private sealed record Play(Guid GameId, Guid ProfileId, string GameType, int Points, DateTimeOffset StartedAt);

    public static async Task<View> LoadAsync(AppDbContext db, Guid profileId, GameCatalog catalog, CancellationToken ct)
    {
        var games = db.Games.AsNoTracking().Where(g => g.Status == "finished" && g.Players.Any(p => p.ProfileId == profileId));
        var parties = await games.Select(g => new Party(g.Id, g.Edition, g.EndedAt, g.Ending == "everyone")).ToListAsync(ct);
        if (parties.Count == 0) return new View(0);
        var ids = games.Select(g => g.Id);
        var seats = await db.GamePlayers.AsNoTracking().Where(p => p.ProfileId != null && ids.Contains(p.GameId))
            .Select(p => new Seat(p.GameId, p.PlayerId, p.ProfileId!.Value, p.Score, p.Rank, p.JoinedAt, p.Name)).ToListAsync(ct);
        var mySeats = seats.Where(s => s.ProfileId == profileId).Select(s => s.PlayerId).ToList();
        var awards = await db.GameAwards.AsNoTracking().Where(a => ids.Contains(a.GameId) && mySeats.Contains(a.PlayerId))
            .Select(a => new SeatAward(a.GameId, a.PlayerId, a.Icon, a.Title, a.Why)).ToListAsync(ct);
        var rounds = await db.GameRounds.AsNoTracking().Where(r => r.EndedAt != null && ids.Contains(r.GameId))
            .Select(r => new Round(r.GameId, r.RoundIndex, r.GameType, r.StartedAt)).ToListAsync(ct);
        var bonuses = Room.BonusReasons;
        var points = await db.ScoreEvents.AsNoTracking().Where(e => ids.Contains(e.GameId) && !bonuses.Contains(e.Reason))
            .GroupBy(e => new { e.GameId, e.PlayerId, e.RoundIndex, e.GameType })
            .Select(g => new RoundPoints(g.Key.GameId, g.Key.PlayerId, g.Key.RoundIndex, g.Key.GameType, g.Sum(e => e.Points)))
            .ToListAsync(ct);
        return Build(profileId, parties, seats, rounds, points, catalog, EditionCatalog.Shared, awards);
    }

    public static View Build(Guid me, IReadOnlyList<Party> parties, IReadOnlyList<Seat> seats, IReadOnlyList<Round> rounds,
        IReadOnlyList<RoundPoints> points, GameCatalog catalog, EditionCatalog editions, IReadOnlyList<SeatAward>? awards = null)
    {
        // The same phone can have had two seats at one party (it left and joined again): the better one counts.
        var mine = seats.Where(s => s.ProfileId == me).GroupBy(s => s.GameId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.Rank ?? int.MaxValue).ThenByDescending(s => s.Score).First());
        var attended = parties.Where(p => mine.ContainsKey(p.Id)).OrderByDescending(p => p.EndedAt).ToList();
        if (attended.Count == 0) return new View(0);

        var plays = PlaysOf(seats, rounds, points, parties.Where(p => p.Everyone).Select(p => p.Id).ToHashSet()).Where(p => catalog.Contains(p.GameType)).ToList();
        var editionOf = attended.ToDictionary(p => p.Id, p => editions.Get(p.Edition));
        GameInfo Skinned(Play p) => editionOf[p.GameId].Skin(catalog.Info(p.GameType));

        var lines = plays.Where(p => editionOf.ContainsKey(p.GameId)).GroupBy(p => p.GameType).Where(g => g.Any(p => p.ProfileId == me)).Select(g =>
        {
            var own = g.Where(p => p.ProfileId == me).ToList();
            var ranked = g.GroupBy(p => p.ProfileId).Where(x => x.Count() >= PlaysToRank).ToDictionary(x => x.Key, x => x.Average(p => p.Points));
            var place = ranked.Count > 1 && ranked.TryGetValue(me, out var avg) ? ranked.Values.Count(a => a > avg) + 1 : (int?)null;
            var info = Skinned(own.MaxBy(p => p.StartedAt)!); // named as they last knew it
            return new GameLine(g.Key, info.Name, info.Icon, own.Count, Rounded(own.Average(p => p.Points)), own.Max(p => p.Points), place, place is null ? null : ranked.Count);
        }).OrderByDescending(l => l.Plays).ThenByDescending(l => l.Average).ToList();

        var tops = plays.Where(p => p.ProfileId == me && p.Points > 0 && editionOf.ContainsKey(p.GameId)).GroupBy(p => p.GameId)
            .ToDictionary(g => g.Key, g => g.MaxBy(p => p.Points)!);
        return new View(
            attended.Count,
            mine.Values.Count(s => s.Rank == 1),
            mine.Values.Count(s => s.Rank is >= 1 and <= 3),
            mine.Values.Sum(s => s.Score),
            mine.Values.Max(s => s.Score),
            lines.Where(l => l.Average > 0).MaxBy(l => l.Average),
            lines,
            attended.GroupBy(p => editionOf[p.Id]).Select(g =>
            {
                var own = g.Select(p => mine[p.Id]).ToList();
                return new EditionLine(g.Key.Id, g.Key.Label, g.Key.Emoji, own.Count, own.Count(s => s.Rank == 1), own.Max(s => s.Score));
            }).OrderByDescending(e => e.Parties).ToList(),
            attended.Take(RecentParties).Select(p =>
            {
                var top = tops.TryGetValue(p.Id, out var t) ? new TopMoment(Skinned(t).Name, Skinned(t).Icon, t.Points) : null;
                // Awards from any of their seats at that party (a phone that rejoined has two).
                var seatIds = seats.Where(s => s.ProfileId == me && s.GameId == p.Id).Select(s => s.PlayerId).ToHashSet();
                var won = (awards ?? []).Where(a => a.GameId == p.Id && seatIds.Contains(a.PlayerId)).Select(a => new AwardLine(a.Icon, a.Title, a.Why)).ToList();
                return new RecentLine(p.EndedAt, editionOf[p.Id].Label, editionOf[p.Id].Emoji, mine[p.Id].Rank, mine[p.Id].Score, top, p.Everyone, mine[p.Id].Name, won);
            }).ToList());
    }

    /// <summary>
    /// Who played what. A round with no points is still a play, or averages would only count good rounds,
    /// unless they weren't there for it: they joined after it began, or left the party early.
    /// </summary>
    private static IEnumerable<Play> PlaysOf(IReadOnlyList<Seat> seats, IReadOnlyList<Round> rounds, IReadOnlyList<RoundPoints> points, IReadOnlySet<Guid> everyone)
    {
        var scored = points.ToDictionary(p => (p.GameId, p.PlayerId, p.Round, p.GameType), p => p.Points);
        var seatsAt = seats.ToLookup(s => s.GameId);
        foreach (var r in rounds)
            foreach (var s in seatsAt[r.GameId])
            {
                var has = scored.TryGetValue((r.GameId, s.PlayerId, r.Index, r.GameType), out var pts);
                // No ranks in a no-losers party, so there everyone who'd joined counts as there for the round.
                if (has || ((s.Rank is not null || everyone.Contains(r.GameId)) && s.JoinedAt <= r.StartedAt)) yield return new Play(r.GameId, s.ProfileId, r.GameType, pts, r.StartedAt);
            }
    }

    private static int Rounded(double x) => (int)Math.Round(x, MidpointRounding.AwayFromZero);
}
