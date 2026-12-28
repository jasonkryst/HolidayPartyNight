using Microsoft.EntityFrameworkCore;
using NorthPole.Core.Rooms;

namespace NorthPole.Api.Persistence;

/// <summary>
/// Deletes a player's record: takes the person out of every past party and leaves the party, so everyone
/// else's scores and places stay right. A party they're playing now keeps their name, but not the link.
/// </summary>
public static class PlayerErasure
{
    public const string Name = "Former player";
    /// <summary>No real player can have this one, whatever they call themselves. Drawn as a plain face.</summary>
    public const string Avatar = "";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>Returns how many past and present parties were affected.</summary>
    public static Task<int> RunAsync(Guid profileId, RoomManager rooms, DbWriteQueue queue, CancellationToken ct)
    {
        // Rooms first, so nothing they save from here on carries the profile; then in turn behind what they already sent.
        var playing = rooms.Rooms.Select(r => r.ForgetProfile(profileId)).OfType<Guid>().ToList();
        return queue.RunAsync(db => db.GamePlayers.Where(p => p.ProfileId == profileId).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Name, p => playing.Contains(p.GameId) ? p.Name : Name)
            .SetProperty(p => p.Avatar, p => playing.Contains(p.GameId) ? p.Avatar : Avatar)
            .SetProperty(p => p.ProfileId, (Guid?)null)), Timeout, ct);
    }
}
