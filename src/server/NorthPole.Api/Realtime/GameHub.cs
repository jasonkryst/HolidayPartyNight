using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using NorthPole.Core.Rooms;

namespace NorthPole.Api.Realtime;

/// <summary>
/// Real-time endpoint for the TV ("host") and phones ("players").
/// Server → client messages: "state" (a full view snapshot), "events" (cues and drawing
/// strokes, TV and watch screens only) and "kicked". Client → server: the methods below.
/// Roles: the TV (host token), extra watch-only screens (watch token) and phones (players).
/// </summary>
public sealed class GameHub(RoomManager rooms, ConnectionRegistry registry, NorthPole.Api.Security.HubGuard guard, ILogger<GameHub> log) : Hub
{
    public static string HostGroup(string code) => $"host:{code}";

    private const string TooManyTries = "Too many tries. Wait a minute and try again.";

    private string Ip => NorthPole.Api.Security.ClientAddress.Key(Context.GetHttpContext());

    public async Task<object> JoinAsHost(string code, string hostToken)
    {
        if (!guard.JoinAllowed(Ip)) return new { ok = false, error = TooManyTries };
        var room = rooms.Find(code);
        if (room is null || !room.IsHostToken(hostToken))
        {
            guard.JoinFailed(Ip);
            return new { ok = false, error = "That party has ended. Start a new one!" };
        }

        Release(registry.Get(Context.ConnectionId)); // joining again on one connection counts once
        registry.Set(Context.ConnectionId, new ClientInfo(room.Code, ClientRole.Host, null));
        room.HostConnections++;
        await Groups.AddToGroupAsync(Context.ConnectionId, HostGroup(room.Code));
        // Only the TV learns the watch token, to show the "Add a screen" link.
        return new { ok = true, view = room.HostView(), strokes = room.QueryRound("strokes"), watchToken = room.WatchToken };
    }

    /// <summary>
    /// An extra screen (a second TV) that shows what the TV shows and controls nothing: it gets the host's
    /// snapshots and cues, but every command checks for a player or the host, so it can't skip or end anything.
    /// </summary>
    public async Task<object> JoinAsWatcher(string code, string watchToken)
    {
        if (!guard.JoinAllowed(Ip)) return new { ok = false, error = TooManyTries };
        var room = rooms.Find(code);
        if (room is null || !room.IsWatchToken(watchToken))
        {
            guard.JoinFailed(Ip);
            return new { ok = false, error = "That party has ended, or this screen's link is out of date." };
        }

        var previous = registry.Get(Context.ConnectionId);
        if (previous is not { Role: ClientRole.Watcher } || previous.RoomCode != room.Code)
        {
            if (!room.TryAddWatchScreen())
                return new { ok = false, error = $"This party already has {Room.MaxWatchScreens} extra screens." };
            Release(previous);
            registry.Set(Context.ConnectionId, new ClientInfo(room.Code, ClientRole.Watcher, null));
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, HostGroup(room.Code));
        log.LogInformation("A watch screen joined {Room}", room.Code);
        return new { ok = true, view = room.HostView(), strokes = room.QueryRound("strokes") };
    }

    public object JoinAsPlayer(string code, string? name, string? avatar, string? token)
    {
        if (!guard.JoinAllowed(Ip)) return new { ok = false, error = TooManyTries };
        var room = rooms.Find(code);
        if (room is null) { guard.JoinFailed(Ip); return new { ok = false, error = "No party with that code. Check the TV!" }; }
        var result = room.Join(name, avatar, token);
        if (!result.Ok) return new { ok = false, error = result.Error };
        var player = result.Player!;
        if (registry.Get(Context.ConnectionId) is { Role: not ClientRole.Player } previous) Release(previous); // a screen turned phone
        registry.Set(Context.ConnectionId, new ClientInfo(room.Code, ClientRole.Player, player.Id));
        log.LogInformation("{Name} joined {Room}", player.Name, room.Code);
        return new { ok = true, token = player.Token, playerId = player.Id, view = room.PlayerView(player.Id) };
    }

    /// <summary>Links this seat to the phone's long-lived profile id, for stats across parties.</summary>
    public void SetProfile(string? profileId)
    {
        if (Me() is not { } me || !guard.MessageAllowed(Context.ConnectionId) || !Guid.TryParse(profileId, out var id) || id == Guid.Empty) return;
        me.Room.SetProfile(me.PlayerId, id);
    }

    /// <summary>In-game action (answer, vote, tap, stroke...). Fire-and-forget; results arrive via "state".</summary>
    public void Act(string action, JsonElement data)
    {
        if (Me() is not { } me || !guard.MessageAllowed(Context.ConnectionId)) return;
        me.Room.PlayerAction(me.PlayerId, action, data);
    }

    /// <summary>Float an emoji reaction up the TV.</summary>
    public void React(string emoji)
    {
        if (Me() is not { } me || emoji is null || emoji.Length > 8 || !guard.MessageAllowed(Context.ConnectionId)) return;
        me.Room.React(me.PlayerId, emoji);
    }

    /// <summary>Send a Holiday Note to one player (toPlayerId) or everyone (null). Returns an error or null.</summary>
    public string? SendNote(string? toPlayerId, string? text, bool anonymous)
    {
        if (Me() is not { } me) return "You're not in a party.";
        if (!guard.MessageAllowed(Context.ConnectionId)) return "Slow down, elf!";
        Guid? to = Guid.TryParse(toPlayerId, out var g) ? g : null;
        return me.Room.SendNote(me.PlayerId, to, text, anonymous);
    }

    /// <summary>A shout-out for the guest of honor's Spotlight wall on the TV. Returns an error or null.</summary>
    public string? SendSpotlight(string? text, bool anonymous)
    {
        if (Me() is not { } me) return "You're not in a party.";
        if (!guard.MessageAllowed(Context.ConnectionId)) return "Slow down, elf!";
        return me.Room.SendSpotlight(me.PlayerId, text, anonymous);
    }

    /// <summary>Lobby/flow commands. Returns an error message, or null on success.</summary>
    public string? Command(string command, JsonElement data)
    {
        if (Me() is not { } me) return "You're not in a party.";
        if (!guard.MessageAllowed(Context.ConnectionId)) return "Slow down, elf!";
        var room = me.Room;
        var id = me.PlayerId;
        switch (command)
        {
            case "configure":
                List<string>? playlist = null;
                if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("playlist", out var pl) && pl.ValueKind == JsonValueKind.Array)
                    playlist = pl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList();
                Pace? pace = null;
                if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("pace", out var pc) && Enum.TryParse<Pace>(pc.GetString(), true, out var p)) pace = p;
                bool? doubleFinale = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("doubleFinale", out var df) && df.ValueKind is JsonValueKind.True or JsonValueKind.False ? df.GetBoolean() : null;
                bool? surprises = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("surprises", out var sp) && sp.ValueKind is JsonValueKind.True or JsonValueKind.False ? sp.GetBoolean() : null;
                Ending? ending = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("ending", out var en) && en.ValueKind == JsonValueKind.String && Enum.TryParse<Ending>(en.GetString(), true, out var e) && Enum.IsDefined(e) ? e : null;
                return room.Configure(id, playlist, pace, doubleFinale, surprises, ending);
            case "edition":
                var editionId = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var ed) ? ed.GetString() : null;
                return room.ChooseEdition(id, editionId);
            case "occasion":
                var occasionId = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var oc) && oc.ValueKind == JsonValueKind.String ? oc.GetString() : null;
                return room.ChooseOccasion(id, occasionId);
            case "start": return room.StartGame(id);
            case "advance": return room.Advance(id);
            case "end": return room.EndGame(id);
            case "playAgain": return room.PlayAgain(id);
            case "kick":
                var target = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("playerId", out var t) && Guid.TryParse(t.GetString(), out var g) ? g : Guid.Empty;
                return room.Kick(id, target) ? null : "Can't remove that player right now.";
            case "guest":
                // No id (or null) takes the crown away; anything that isn't a player's id is refused.
                Guid? crowned = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("playerId", out var gp) && gp.ValueKind != JsonValueKind.Null
                    ? gp.ValueKind == JsonValueKind.String && Guid.TryParse(gp.GetString(), out var gg) ? gg : Guid.Empty
                    : null;
                return room.SetGuest(id, crowned);
            case "familyFacts":
                return ReadFacts(data) is { } facts ? room.SetFamilyFacts(id, facts) : "Those facts didn't come through. Try again.";
            case "pause": return room.SetPaused(id, true);
            case "resume": return room.SetPaused(id, false);
            case "openPredictions": return room.OpenPredictions(id, ReadText(data, "first"), ReadText(data, "second"));
            case "predict": return ReadScore(data) is { } guess ? room.Predict(id, guess.First, guess.Second) : "Enter both scores.";
            case "lockPredictions": return room.ClosePredictions(id);
            case "finalScore": return ReadScore(data) is { } final ? room.SettlePredictions(id, final.First, final.Second) : "Enter both scores.";
            case "cancelPredictions": return room.CancelPredictions(id);
            case "bet":
                var pick = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("playerId", out var bp) && Guid.TryParse(bp.GetString(), out var bg) ? bg : Guid.Empty;
                return room.PlaceBet(id, pick);
            case "mission":
                var done = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("done", out var md) && md.ValueKind == JsonValueKind.True;
                return room.JudgeMission(id, done);
            case "rename":
                var name = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("name", out var n) ? n.GetString() : null;
                var avatar = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("avatar", out var a) ? a.GetString() : null;
                return room.Rename(id, name, avatar) ? null : "You can only change that in the lobby.";
            default: return "Unknown command.";
        }
    }

    /// <summary>A string property, or "" for anything else.</summary>
    private static string ReadText(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>{ first, second } as whole numbers, or null.</summary>
    private static Room.TeamScore? ReadScore(JsonElement data)
    {
        static int? Number(JsonElement d, string name) => d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
        return data.ValueKind == JsonValueKind.Object && Number(data, "first") is { } a && Number(data, "second") is { } b ? new Room.TeamScore(a, b) : null;
    }

    /// <summary>{ facts: [{ question, answer, wrong1, wrong2 }] }, or null if it isn't that. Reads one more than allowed, so the room can refuse it.</summary>
    private static List<NorthPole.Core.Games.FamilyTree.FamilyFact>? ReadFacts(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("facts", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        return list.EnumerateArray().Take(Room.MaxFacts + 1)
            .Select(f => new NorthPole.Core.Games.FamilyTree.FamilyFact(ReadText(f, "question"), ReadText(f, "answer"), ReadText(f, "wrong1"), ReadText(f, "wrong2"))).ToList();
    }

    /// <summary>The TV's own "next" button (keyboard/remote).</summary>
    public void HostAdvance()
    {
        var info = registry.Get(Context.ConnectionId);
        if (info is not { Role: ClientRole.Host }) return;
        rooms.Find(info.RoomCode)?.HostAdvance();
    }

    /// <summary>Full drawing for a TV that missed strokes (reconnect / tab refocus).</summary>
    public object? GetStrokes()
    {
        var info = registry.Get(Context.ConnectionId);
        return info is null ? null : rooms.Find(info.RoomCode)?.QueryRound("strokes");
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        guard.Forget(Context.ConnectionId);
        Release(registry.Remove(Context.ConnectionId));
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>Undoes what a connection's role counted: the TV's connection, a watch screen's seat, a phone's presence.</summary>
    private void Release(ClientInfo? info)
    {
        if (info is null || rooms.Find(info.RoomCode) is not { } room) return;
        switch (info.Role)
        {
            case ClientRole.Host: room.HostConnections = Math.Max(0, room.HostConnections - 1); break;
            case ClientRole.Watcher: room.RemoveWatchScreen(); break;
            case ClientRole.Player when info.PlayerId is { } pid && !registry.PlayerHasOtherConnections(pid, Context.ConnectionId):
                room.SetConnected(pid, false); break;
        }
    }

    private (Room Room, Guid PlayerId)? Me()
    {
        var info = registry.Get(Context.ConnectionId);
        if (info is not { Role: ClientRole.Player, PlayerId: { } pid }) return null;
        var room = rooms.Find(info.RoomCode);
        return room is null ? null : (room, pid);
    }
}
