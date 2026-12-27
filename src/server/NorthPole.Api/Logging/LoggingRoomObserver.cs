using NorthPole.Core.Players;
using NorthPole.Core.Rooms;

namespace NorthPole.Api.Logging;

/// <summary>Logs each party's story (game start, rounds, players, the winner), then passes every event on unchanged.</summary>
public sealed class LoggingRoomObserver(IRoomObserver inner, ILoggerFactory loggers) : IRoomObserver
{
    private readonly ILogger _log = loggers.CreateLogger(LogCategories.Games);

    public void GameStarted(Room room, IReadOnlyList<Player> players, IReadOnlyList<string> playlist)
    {
        _log.LogInformation("Room {Room} started a {Edition} party: {Players} players, {Games} games ({Playlist})",
            room.Code, room.Edition.Id, players.Count, playlist.Count, string.Join(", ", playlist));
        inner.GameStarted(room, players, playlist);
    }

    public void PlayerJoined(Room room, Player player)
    {
        _log.LogDebug("Room {Room}: {Player} joined mid-party", room.Code, player.Name);
        inner.PlayerJoined(room, player);
    }

    public void ProfileLinked(Room room, Player player) => inner.ProfileLinked(room, player);

    public void RoundStarted(Room room, int roundIndex, string gameId)
    {
        _log.LogInformation("Room {Room}: round {Round} ({Game}) started", room.Code, roundIndex + 1, gameId);
        inner.RoundStarted(room, roundIndex, gameId);
    }

    public void ContentDrawn(Room room, IReadOnlyList<Guid> contentIds) => inner.ContentDrawn(room, contentIds);

    public void PointsAwarded(Room room, int roundIndex, string gameId, Player player, int points, string reason)
    {
        _log.LogDebug("Room {Room}: {Player} +{Points} ({Reason})", room.Code, player.Name, points, reason);
        inner.PointsAwarded(room, roundIndex, gameId, player, points, reason);
    }

    public void RoundEnded(Room room, int roundIndex, string gameId)
    {
        _log.LogInformation("Room {Room}: round {Round} ({Game}) ended", room.Code, roundIndex + 1, gameId);
        inner.RoundEnded(room, roundIndex, gameId);
    }

    public void GameEnded(Room room, IReadOnlyList<Player> ranking)
    {
        var winner = ranking.Count > 0 ? ranking[0] : null;
        _log.LogInformation("Room {Room} finished: {Winner} won with {Score} points ({Players} players)",
            room.Code, winner?.Name ?? "nobody", winner?.Score ?? 0, ranking.Count);
        inner.GameEnded(room, ranking);
    }
}
