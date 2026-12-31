using Microsoft.EntityFrameworkCore;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Data.Entities;

namespace NorthPole.Api.Persistence;

/// <summary>Turns room lifecycle events into game history rows.</summary>
public sealed class GameRecorder(DbWriteQueue queue) : IRoomObserver
{
    public void GameStarted(Room room, IReadOnlyList<Player> players, IReadOnlyList<string> playlist)
    {
        var record = new GameRecord
        {
            Id = room.GameId,
            RoomCode = room.Code,
            Playlist = playlist.ToList(),
            Pace = room.Pace.ToString().ToLowerInvariant(),
            Edition = room.Edition.Id,
            Occasion = room.Occasion?.Id,
            Ending = room.Ending.ToString().ToLowerInvariant(),
            Players = players.Select(p => new GamePlayerRecord { GameId = room.GameId, PlayerId = p.Id, Name = p.Name, Avatar = p.Avatar, JoinedAt = p.JoinedAt, ProfileId = p.ProfileId }).ToList(),
        };
        queue.Enqueue(db => { db.Games.Add(record); return Task.CompletedTask; });
    }

    public void PlayerJoined(Room room, Player player)
    {
        if (room.Stage == RoomStage.Lobby) return; // recorded when the game starts
        var gameId = room.GameId;
        var rec = new GamePlayerRecord { GameId = gameId, PlayerId = player.Id, Name = player.Name, Avatar = player.Avatar, JoinedAt = player.JoinedAt, ProfileId = player.ProfileId };
        queue.Enqueue(async db =>
        {
            if (!await db.GamePlayers.AnyAsync(x => x.GameId == gameId && x.PlayerId == rec.PlayerId)) db.GamePlayers.Add(rec);
        });
    }

    public void ProfileLinked(Room room, Player player)
    {
        var (gameId, playerId, profileId) = (room.GameId, player.Id, player.ProfileId);
        // Off the game loop, like every other query: until it's done, the room just doesn't know yet.
        if (profileId is { } id) queue.Enqueue(db => SeenContent.LoadAsync(db, room, playerId, id));
        // A new phone in the lobby may make this the same family as a past party: look for its champion again.
        if (profileId is not null && room.Stage == RoomStage.Lobby) queue.Enqueue(db => DefendingChampion.LoadAsync(db, room));
        // The phone sends its profile just after joining; patch the history row if the game already started. Not once
        // it's over: a phone that deleted its record on the end screen has a new profile, which wasn't at this party.
        if (room.Stage is RoomStage.Lobby or RoomStage.Finished) return;
        queue.Enqueue(db => db.GamePlayers.Where(x => x.GameId == gameId && x.PlayerId == playerId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProfileId, profileId)));
    }

    public void RoundStarted(Room room, int roundIndex, string gameId)
    {
        var rec = new GameRoundRecord { GameId = room.GameId, RoundIndex = roundIndex, GameType = gameId };
        queue.Enqueue(async db =>
        {
            // After a server restart an interrupted game is played again from the start: forget the first try's points.
            var again = await db.GameRounds.Where(r => r.GameId == rec.GameId && r.RoundIndex == roundIndex)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.StartedAt, rec.StartedAt).SetProperty(r => r.EndedAt, (DateTimeOffset?)null));
            if (again == 0) db.GameRounds.Add(rec);
            else await db.ScoreEvents.Where(e => e.GameId == rec.GameId && e.RoundIndex == roundIndex && e.GameType == gameId).ExecuteDeleteAsync();
        });
    }

    public void ContentDrawn(Room room, IReadOnlyList<Guid> contentIds)
    {
        var gameId = room.GameId;
        // Adds to the list, so a restarted round keeps what the players already saw. Read-then-write is
        // safe because this queue is the only writer.
        queue.Enqueue(async db =>
        {
            if (await db.Games.FirstOrDefaultAsync(g => g.Id == gameId) is { } game) game.ContentIds = [.. game.ContentIds, .. contentIds];
        });
    }

    public void PointsAwarded(Room room, int roundIndex, string gameId, Player player, int points, string reason)
    {
        var ev = new ScoreEventRecord { GameId = room.GameId, PlayerId = player.Id, RoundIndex = roundIndex, GameType = gameId, Points = points, Reason = reason };
        queue.Enqueue(db => { db.ScoreEvents.Add(ev); return Task.CompletedTask; });
    }

    public void RoundEnded(Room room, int roundIndex, string gameId)
    {
        var game = room.GameId;
        var scores = room.Players.Select(p => (p.Id, p.Score)).ToList();
        var now = DateTimeOffset.UtcNow;
        queue.Enqueue(async db =>
        {
            await db.GameRounds.Where(r => r.GameId == game && r.RoundIndex == roundIndex)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.EndedAt, now));
            await UpdateScores(db, game, scores, null);
        });
    }

    public void GameEnded(Room room, IReadOnlyList<Player> ranking)
    {
        var game = room.GameId;
        var scores = ranking.Select(p => (p.Id, p.Score)).ToList();
        var everyone = room.ScoresHidden;
        var awards = room.GivenAwards;
        var now = DateTimeOffset.UtcNow;
        queue.Enqueue(async db =>
        {
            // Saved so each player can print their certificate later (#239). Edition text, never anything typed by players.
            db.GameAwards.AddRange(awards.Select(a => new GameAwardRecord { GameId = game, PlayerId = a.PlayerId, Icon = Clip(a.Icon, 16), Title = Clip(a.Title, 80), Why = Clip(a.Why, 160) }));
            // A no-losers party (#247) keeps its scores for game averages, but nobody gets a place.
            await UpdateScores(db, game, scores, ranks: !everyone);
            await db.Games.Where(g => g.Id == game)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, "finished").SetProperty(g => g.EndedAt, now));
        });
    }

    private static async Task UpdateScores(Data.AppDbContext db, Guid game, List<(Guid Id, int Score)> scores, bool? ranks)
    {
        var rows = await db.GamePlayers.Where(p => p.GameId == game).ToListAsync();
        // Standard competition ranking: ties share a place.
        var ordered = scores.OrderByDescending(s => s.Score).ToList();
        foreach (var row in rows)
        {
            var s = scores.FirstOrDefault(x => x.Id == row.PlayerId);
            if (s.Id == Guid.Empty) continue;
            row.Score = s.Score;
            if (ranks == true) row.Rank = ordered.FindIndex(x => x.Score == s.Score) + 1;
        }
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
