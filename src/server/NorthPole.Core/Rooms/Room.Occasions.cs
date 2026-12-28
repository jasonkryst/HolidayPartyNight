using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;

namespace NorthPole.Core.Rooms;

/// <summary>
/// The party's occasion (Birthday, Snow Day…), for editions that have them. The host picks it in the
/// lobby; it tilts the content and may bring its own line-up, longer timers or a finale song.
/// </summary>
public sealed partial class Room
{
    /// <summary>An occasion must fill this many different games without repeating an item.</summary>
    public const int OccasionPartyGames = 10;

    /// <summary>Null when the party's edition has no occasions.</summary>
    public Occasion? Occasion { get; private set; }

    /// <summary>The games a new party starts with: the occasion's (if it has its own), within what the admin allows.</summary>
    private List<string> LineUp()
    {
        var games = DefaultGames(Edition);
        games = games.Where(Offered).ToList();
        if (Occasion?.Games is not { } own) return games;
        var allowed = own.Where(games.Contains).ToList();
        return allowed.Count > 0 ? allowed : games;
    }

    /// <summary>The host picks the occasion in the lobby. Returns an error, or null.</summary>
    public string? ChooseOccasion(Guid byPlayer, string? occasionId)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can change the occasion.";
            if (Stage != RoomStage.Lobby) return "The occasion can only change in the lobby.";
            var next = Edition.Occasions.FirstOrDefault(o => o.Id.Equals(occasionId, StringComparison.OrdinalIgnoreCase));
            if (next is null) return "That occasion isn't available for this theme.";
            if (next.Id == Occasion?.Id) return null;
            if (OccasionProblem(next) is { } problem) return problem;
            // A line-up the host hasn't touched follows the occasion; one they've arranged is theirs.
            var untouched = _playlist.SequenceEqual(LineUp());
            Occasion = next;
            GamesFollowParty(untouched);
            MarkDirty();
            Changed();
            return null;
        }
    }

    /// <summary>This edition's items for a game type: the database's, else the built-in ones, else any edition's.</summary>
    private IReadOnlyList<ContentItem> EditionPool(string gameType)
    {
        IReadOnlyList<ContentItem> all = _content.GetItems(gameType);
        IReadOnlyList<ContentItem> pool = all.Where(i => i.In(Edition.Id)).ToList();
        if (pool.Count == 0) pool = SeedContent.For(gameType).Where(i => i.In(Edition.Id)).ToList();
        if (pool.Count == 0) pool = all;
        return pool.Count > 0 ? pool : SeedContent.For(gameType);
    }

    /// <summary>The items an occasion may use. If every item belongs to other occasions, use them anyway: never an empty round.</summary>
    private IReadOnlyList<ContentItem> ContentPool(string gameType, Occasion? occasion)
    {
        var pool = EditionPool(gameType);
        var fits = pool.Where(i => i.Fits(occasion)).ToList();
        return fits.Count > 0 ? fits : pool;
    }

    /// <summary>
    /// Why an occasion can't be picked, or null. It needs questions of its own, and enough content in
    /// total for a full-size party of <see cref="OccasionPartyGames"/> different games without repeats.
    /// </summary>
    private string? OccasionProblem(Occasion occasion)
    {
        if (occasion.Id == Edition.Occasions[0].Id) return null; // the default is the edition itself
        var left = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var (filled, own) = (0, false);
        foreach (var game in (occasion.Games ?? Edition.Games).Where(_catalog.Contains))
        {
            if (_catalog.Info(game).NeedsFacts) continue; // only playable once the host writes some
            if (_catalog.ContentNeeded(game, MaxPlayers, _settings.For(game)) is not { } need) { filled++; continue; }
            if (!left.TryGetValue(need.Type, out var have))
            {
                var fits = EditionPool(need.Type).Where(i => i.Fits(occasion)).ToList();
                own |= fits.Any(i => i.IsFor(occasion));
                have = fits.Count;
            }
            if (have >= need.Count) { filled++; have -= need.Count; }
            left[need.Type] = have;
        }
        if (!own) return $"{occasion.Label} has no questions of its own yet.";
        return filled >= OccasionPartyGames ? null
            : $"{occasion.Label} needs more questions: only {filled} of {OccasionPartyGames} games could avoid repeats.";
    }

    private object? OccasionView() => Occasion is { } o ? new { id = o.Id, label = o.Label, emoji = o.Emoji, relaxed = o.Relaxed } : null;

    private object? OccasionChoiceView() => Edition.Occasions.Count < 2 ? null : new
    {
        current = Occasion?.Id,
        options = Edition.Occasions.Select(o => new { id = o.Id, label = o.Label, emoji = o.Emoji, blurb = o.Blurb, problem = OccasionProblem(o) }),
    };
}
