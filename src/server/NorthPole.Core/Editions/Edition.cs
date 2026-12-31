using NorthPole.Core.Games;

namespace NorthPole.Core.Editions;

/// <summary>When an edition is "in season": a window around an anchor date (the holiday itself).</summary>
public sealed record EditionCalendar(string Anchor, string Start, string End);

/// <summary>An edition's own name, icon and how-to for a game it re-skins (any field left null keeps the game's own).</summary>
public sealed record GameSkin(string? Name, string? Icon, string? Tagline, IReadOnlyList<string>? HowTo, string? Art = null);

public sealed record AwardText(string Icon, string Title, string Why);

/// <summary>One avatar players can pick: an emoji on a coloured disc.</summary>
public sealed record AvatarArt(string Id, string Emoji, string Label, string Color);

/// <summary>
/// How an edition looks and sounds, chosen from the client's built-in library (see docs/editions.md):
/// colour overrides for the palette tokens, the falling backdrop, the TV's score rail and the sound-effect pack.
/// </summary>
public sealed record EditionLook(
    IReadOnlyDictionary<string, string>? Colors = null,
    string Backdrop = "snow",
    string ScoreRail = "ornaments",
    string Sounds = "bells")
{
    public static readonly string[] Backdrops = ["snow", "confetti", "leaves", "petals", "stars", "none"];
    public static readonly string[] ScoreRails = ["ornaments", "balloons"];
    public static readonly string[] SoundPacks = ["bells", "pops"];
    /// <summary>The palette roles an edition may recolour (CSS custom properties in tokens.css, without the "--").</summary>
    public static readonly string[] ColorTokens =
        ["pine", "pine-deep", "pine-lit", "cranberry", "cranberry-deep", "gilt", "gilt-deep", "frost", "ice", "ice-deep", "kraft", "kraft-deep", "ink", "leaf", "leaf-deep"];
}

/// <summary>A music-box tune: notes as "E4:1 G4:0.5 -:2" (note or "-" for a rest, then beats).</summary>
public sealed record Song(string Title, int Bpm, string Notes);

/// <summary>
/// One themed version of the party (Christmas, Party Night…): its words, avatars, look, calendar
/// window and default games. Loaded from <c>Editions/Data/&lt;id&gt;.json</c>, with its question packs in
/// <c>Content/Seed/&lt;id&gt;/</c>; adding an edition means adding those files, with no engine or client changes.
/// </summary>
public sealed class Edition
{
    public required string Id { get; init; }
    /// <summary>Full title, e.g. "North Pole Party Night".</summary>
    public required string Name { get; init; }
    /// <summary>Short label for pickers, e.g. "Christmas".</summary>
    public required string Label { get; init; }
    public required string Emoji { get; init; }
    /// <summary>Null for editions that are never picked by date (the year-round fallback).</summary>
    public EditionCalendar? Calendar { get; init; }
    /// <summary>The avatar ids players can pick (one per player, so at least 10).</summary>
    public IReadOnlyList<string> Avatars => AvatarArt.Select(a => a.Id).ToList();
    public required IReadOnlyList<AvatarArt> AvatarArt { get; init; }
    public EditionLook Look { get; init; } = new();
    /// <summary>The music-box tunes played on the TV, in order.</summary>
    public IReadOnlyList<Song> Music { get; init; } = [];
    /// <summary>The games a new party starts with, in order. Hosts can still add any other game.</summary>
    public required IReadOnlyList<string> Games { get; init; }
    public IReadOnlyDictionary<string, GameSkin> Skins { get; init; } = new Dictionary<string, GameSkin>();
    /// <summary>Every word and phrase the engine and the client use. Each edition must define every key Christmas does.</summary>
    public required IReadOnlyDictionary<string, string> Words { get; init; }
    /// <summary>Party awards by id (see Room.AwardRules).</summary>
    public required IReadOnlyDictionary<string, AwardText> Awards { get; init; }
    /// <summary>Friendly awards anyone can get, for a party where everyone gets one (#247). At least one per seat.</summary>
    public IReadOnlyList<AwardText> Cheers { get; init; } = [];
    /// <summary>Secret-mission dares.</summary>
    public required IReadOnlyList<string> Missions { get; init; }
    /// <summary>Quick-reply notes offered on phones.</summary>
    public required IReadOnlyList<string> QuickNotes { get; init; }
    /// <summary>Emoji players can float up the TV.</summary>
    public required IReadOnlyList<string> Reactions { get; init; }

    /// <summary>What a party can be for (Game Night, Birthday…). The first is the default. Empty = no picker.</summary>
    public IReadOnlyList<Occasion> Occasions { get; init; } = [];

    public string Word(string key) => Words.TryGetValue(key, out var w) ? w : key;

    /// <summary>A phrase with {placeholders} filled in, e.g. Say("news.join", ("name", "Bo")).</summary>
    public string Say(string key, params (string Key, object? Value)[] values)
    {
        var s = Word(key);
        foreach (var (k, v) in values) s = s.Replace("{" + k + "}", Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture));
        return s;
    }

    public bool IsAvatar(string? id) => id is not null && AvatarArt.Any(a => a.Id == id);

    /// <summary>A game's info as this edition presents it.</summary>
    public GameInfo Skin(GameInfo info)
    {
        if (!Skins.TryGetValue(info.Id, out var s)) return info;
        return info with { Name = s.Name ?? info.Name, Icon = s.Icon ?? info.Icon, Tagline = s.Tagline ?? info.Tagline, HowTo = s.HowTo ?? info.HowTo, Art = s.Art ?? info.Art };
    }

    /// <summary>What phones and the TV need: theme id, words and avatars (no calendar or game logic).</summary>
    public object ClientView() => new
    {
        id = Id,
        name = Name,
        label = Label,
        emoji = Emoji,
        avatars = Avatars,
        avatarArt = AvatarArt,
        look = Look,
        music = Music,
        words = Words,
        quickNotes = QuickNotes,
        reactions = Reactions,
        // Only what the TV needs: a room's own view says which occasion it is.
        finaleSongs = Occasions.Where(o => o.FinaleSong is not null).ToDictionary(o => o.Id, o => o.FinaleSong),
    };
}
