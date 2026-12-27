using NorthPole.Core.Players;

namespace NorthPole.Core.Rooms;

/// <summary>
/// The guest of honor: at most one player, crowned by the host. They wear a crown on the TV, get a
/// Spotlight wall of shout-outs between games, and an award at the podium whoever wins.
/// </summary>
public sealed partial class Room
{
    /// <summary>Shout-outs kept on the Spotlight wall; the oldest drop off.</summary>
    public const int SpotlightKept = 20;

    private sealed record Shoutout(long Id, string? From, string? Avatar, string Text);

    private Guid? _guestId;
    private readonly List<Shoutout> _spotlight = [];

    private Player? Guest => _guestId is { } id ? _players.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>The host crowns a player (themselves included), or takes the crown away (null). Returns an error, or null.</summary>
    public string? SetGuest(Guid byPlayer, Guid? target)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can choose the guest of honor.";
            if (Stage == RoomStage.Finished) return "The party's over! Choose a guest of honor for the next one.";
            if (target is { } t && _players.All(p => p.Id != t)) return "That player isn't in the party.";
            if (target == Guest?.Id) return null;
            var untouched = _playlist.SequenceEqual(LineUp());
            _guestId = target;
            GamesFollowGuest(untouched);
            _spotlight.Clear(); // it was written to someone else
            if (Guest is { } g) AddNews("guest", $"👑 {g.Name} is the guest of honor!", g.Avatar);
            MarkDirty();
            Changed();
            return null;
        }
    }

    /// <summary>A game about the guest is only offered while there is one.</summary>
    private bool Offered(string gameId) => Guest is not null || !_catalog.Contains(gameId) || !_catalog.Info(gameId).NeedsGuest;

    /// <summary>
    /// In the lobby, a line-up the host hasn't touched gains and loses the guest's games with the crown.
    /// One they arranged only loses them. Mid-party the games stay put, and someone steps in as guest.
    /// </summary>
    private void GamesFollowGuest(bool untouched)
    {
        if (Stage != RoomStage.Lobby) return;
        var left = _playlist.Where(Offered).ToList();
        _playlist = untouched || left.Count == 0 ? LineUp() : left;
    }

    /// <summary>
    /// A shout-out to the guest, shown on the TV between games and in the guest's own notes.
    /// It is a note like any other: same length limit and same wait between notes.
    /// </summary>
    public string? SendSpotlight(Guid fromId, string? text, bool anonymous)
    {
        lock (_sync)
        {
            Touch();
            if (CheckNote(fromId, ref text, out var from) is { } error) return error;
            if (Guest is not { } guest) return "There's no guest of honor right now.";
            if (guest.Id == fromId) return "The Spotlight is for everyone else to write to you!";
            _spotlight.Add(new Shoutout(++_newsSeq, anonymous ? null : from!.Name, anonymous ? null : from!.Avatar, text!));
            if (_spotlight.Count > SpotlightKept) _spotlight.RemoveAt(0);
            Deliver(guest.Id, new Note(_newsSeq, Sender(from!, anonymous), text!, false));
            _lastNote[fromId] = _clock.Now;
            MarkDirty();
            Changed();
            return null;
        }
    }

    /// <summary>Only on the scores screen, where the TV shows it.</summary>
    private object? SpotlightView() => Stage != RoomStage.RoundResults || Guest is null || _spotlight.Count == 0
        ? null
        : _spotlight.Select(s => new { id = s.Id, from = s.From, avatar = s.Avatar, text = s.Text });
}
