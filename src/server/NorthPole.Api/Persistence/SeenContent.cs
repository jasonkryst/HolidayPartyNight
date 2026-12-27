using Microsoft.EntityFrameworkCore;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Data;

namespace NorthPole.Api.Persistence;

/// <summary>Looks up which content a phone's profile saw at its recent parties (any edition).</summary>
public static class SeenContent
{
    /// <summary>Loads it for one player and hands it to their room. Uses only the party history we already keep.</summary>
    public static async Task LoadAsync(AppDbContext db, Room room, Guid playerId, Guid profileId, CancellationToken ct = default)
    {
        var current = room.GameId;
        var recent = await db.Games.AsNoTracking()
            .Where(g => g.Id != current && g.Players.Any(p => p.ProfileId == profileId))
            .OrderByDescending(g => g.StartedAt)
            .Take(Room.RecentParties)
            .Select(g => g.ContentIds)
            .ToListAsync(ct);
        room.SetSeenBefore(playerId, recent.SelectMany(ids => ids));
    }
}
