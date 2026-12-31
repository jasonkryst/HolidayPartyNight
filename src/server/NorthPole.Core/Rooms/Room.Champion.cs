using NorthPole.Core.Players;

namespace NorthPole.Core.Rooms;

/// <summary>A past party's winner, by phone profile, for one edition.</summary>
public sealed record Champion(string Edition, Guid ProfileId, DateTimeOffset WonAt);

/// <summary>
/// The defending champion (#240): the winner of this family's last party of the same edition, when
/// they're here again. Found from the party history by the server (it looks for a previous party,
/// not one in this room, that at least two of tonight's phones played) and handed to the room.
/// </summary>
public sealed partial class Room
{
    private readonly Dictionary<string, Champion> _champions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The phone profiles in the party now, for looking up its champions.</summary>
    public IReadOnlyList<Guid> ProfileIds()
    {
        lock (_sync) return _players.Where(p => p.ProfileId is not null).Select(p => p.ProfileId!.Value).Distinct().ToList();
    }

    /// <summary>Sets the champions found for this party, one per edition. Replaces any found before.</summary>
    public void SetChampions(IEnumerable<Champion> champions)
    {
        lock (_sync)
        {
            var before = ChampionPlayer()?.Id;
            _champions.Clear();
            foreach (var c in champions) _champions[c.Edition] = c;
            if (ChampionPlayer() is { } p && p.Id != before)
                AddNews("champion", $"🏆 {p.Name} is back to defend the title!", p.Avatar);
            MarkDirty();
            Changed();
        }
    }

    /// <summary>Tonight's player holding this edition's title, if they're here.</summary>
    private Player? ChampionPlayer() =>
        _champions.TryGetValue(Edition.Id, out var c) ? _players.FirstOrDefault(p => p.ProfileId == c.ProfileId) : null;

    private object? ChampionView() => !ScoresHidden && ChampionPlayer() is { } p && _champions.TryGetValue(Edition.Id, out var c)
        ? new { id = p.Id, since = $"{Edition.Label} {c.WonAt.Year}" }
        : null;
}
