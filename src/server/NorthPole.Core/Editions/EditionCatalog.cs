using System.Text.Json;
using System.Text.RegularExpressions;
using NorthPole.Core.Games;

namespace NorthPole.Core.Editions;

/// <summary>All editions, loaded from the JSON files embedded in this assembly.</summary>
public sealed partial class EditionCatalog
{
    public const string Christmas = "christmas";
    public const string PartyNight = "party-night";

    private readonly Dictionary<string, Edition> _byId;

    public EditionCatalog(IEnumerable<Edition> editions)
    {
        All = editions.ToList();
        _byId = All.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<Edition> All { get; }

    /// <summary>The edition used when nothing else applies, and for rooms saved before editions existed.</summary>
    public Edition Default => _byId[Christmas];

    public Edition? Find(string? id) => id is not null && _byId.TryGetValue(id, out var e) ? e : null;

    public Edition Get(string? id) => Find(id) ?? Default;

    /// <summary>
    /// Every avatar from every edition, by id. Old games keep their avatars when the edition changes,
    /// so pages such as the Hall of Fame need art for all of them. The first edition to define an id wins.
    /// </summary>
    public IReadOnlyDictionary<string, AvatarArt> AllAvatarArt =>
        All.SelectMany(e => e.AvatarArt).GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());

    private static readonly Lazy<EditionCatalog> Builtin = new(Load);

    /// <summary>The built-in editions (Editions/Data/*.json).</summary>
    public static EditionCatalog Load() => LoadFrom(typeof(EditionCatalog).Assembly
        .GetManifestResourceNames().Where(n => n.StartsWith("edition.", StringComparison.Ordinal))
        .Select(n => { using var s = typeof(EditionCatalog).Assembly.GetManifestResourceStream(n)!; return JsonSerializer.Deserialize<EditionFile>(s, Options)!; }));

    public static EditionCatalog Shared => Builtin.Value;

    /// <summary>A catalog from edition files' text (tests, and checking a new edition before shipping it).</summary>
    public static EditionCatalog FromJson(params string[] files) => LoadFrom(files.Select(f => JsonSerializer.Deserialize<EditionFile>(f, Options)!));

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static EditionCatalog LoadFrom(IEnumerable<EditionFile> files) => new(files.Select(f => new Edition
    {
        Id = f.Id,
        Name = f.Name,
        Label = f.Label,
        Emoji = f.Emoji,
        Calendar = f.Calendar,
        AvatarArt = f.Avatars,
        Look = f.Look ?? new EditionLook(),
        Music = f.Music ?? [],
        Games = f.Games,
        Skins = f.Skins ?? [],
        Words = f.Words,
        Awards = f.Awards,
        Cheers = f.Cheers ?? [],
        Missions = f.Missions,
        QuickNotes = f.QuickNotes,
        Reactions = f.Reactions,
        Occasions = f.Occasions ?? [],
    }).OrderBy(e => e.Id == Christmas ? 0 : 1).ThenBy(e => e.Label));

    /// <summary>Problems with an edition file: missing words, unknown games, too few avatars. Empty when it's fine.</summary>
    public IReadOnlyList<string> Validate(GameCatalog games)
    {
        var problems = new List<string>();
        var reference = Default;
        foreach (var e in All)
        {
            foreach (var key in reference.Words.Keys.Where(k => !e.Words.ContainsKey(k))) problems.Add($"{e.Id}: missing word '{key}'");
            foreach (var key in reference.Awards.Keys.Where(k => !e.Awards.ContainsKey(k))) problems.Add($"{e.Id}: missing award '{key}'");
            foreach (var g in e.Games.Concat(e.Skins.Keys).Where(g => !games.Contains(g))) problems.Add($"{e.Id}: unknown game '{g}'");
            if (e.Avatars.Count < Rooms.Room.MaxPlayers) problems.Add($"{e.Id}: needs at least {Rooms.Room.MaxPlayers} avatars (one per player)");
            if (e.Avatars.Distinct().Count() != e.Avatars.Count) problems.Add($"{e.Id}: duplicate avatars");
            if (e.Missions.Count == 0) problems.Add($"{e.Id}: no missions");
            // Everyone-gets-an-award parties need one distinct cheer per seat, none sharing a regular award's title.
            if (e.Cheers.Count < Rooms.Room.MaxPlayers) problems.Add($"{e.Id}: needs at least {Rooms.Room.MaxPlayers} cheers, has {e.Cheers.Count}");
            foreach (var dup in e.Cheers.GroupBy(c => c.Title, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) problems.Add($"{e.Id}: cheer '{dup.Key}' twice");
            foreach (var cheer in e.Cheers.Where(ch => e.Awards.Values.Any(a => string.Equals(a.Title, ch.Title, StringComparison.OrdinalIgnoreCase)))) problems.Add($"{e.Id}: cheer '{cheer.Title}' is also an award");
            foreach (var cheer in e.Cheers.Where(ch => string.IsNullOrWhiteSpace(ch.Icon) || string.IsNullOrWhiteSpace(ch.Title) || string.IsNullOrWhiteSpace(ch.Why) || ch.Title.Length > 40 || ch.Why.Length > 80)) problems.Add($"{e.Id}: cheer '{cheer.Title}' needs an icon, a title up to 40 and a why up to 80 characters");
            if (e.Reactions.Count is < 4 or > 10 || e.Reactions.Distinct().Count() != e.Reactions.Count) problems.Add($"{e.Id}: needs 4–10 distinct reactions");
            ValidateLook(e, problems);
            ValidateOccasions(e, problems);
            foreach (var (gameId, skin) in e.Skins.Where(s => s.Value.Art is not null))
                if (!GameCatalog.ArtStyles.TryGetValue(gameId, out var styles) || !styles.Contains(skin.Art))
                    problems.Add($"{e.Id}: game '{gameId}' has no art style '{skin.Art}'" + (styles is null ? "" : $" (use {string.Join(", ", styles)})"));
            if (e.Words.TryGetValue("shelfItems", out var shelf) && NorthPole.Core.Games.ShelfShuffle.ShelfShuffleGame.ItemsFrom(shelf).Length < NorthPole.Core.Games.ShelfShuffle.ShelfShuffleGame.MinItems)
                problems.Add($"{e.Id}: \"shelfItems\" needs at least {NorthPole.Core.Games.ShelfShuffle.ShelfShuffleGame.MinItems} different emoji, separated by spaces");
            if (e.Id != Christmas)
                foreach (var g in e.Games.Where(g => !e.Skins.TryGetValue(g, out var s) || s.Name is null))
                    problems.Add($"{e.Id}: game '{g}' needs a name in \"skins\" (its built-in name is Christmas-themed)");
            if (e.Calendar is { } c)
                foreach (var r in new[] { c.Anchor, c.Start, c.End })
                    if (!DateRule.TryParse(r, out _, out var err)) problems.Add($"{e.Id}: {err}");
        }
        return problems;
    }

    /// <summary>
    /// The look, music and avatars reach browsers as CSS values and audio, so they're checked strictly:
    /// known library names only, hex colours only, and well-formed, bounded tunes.
    /// </summary>
    private static void ValidateLook(Edition e, List<string> problems)
    {
        var l = e.Look;
        if (!EditionLook.Backdrops.Contains(l.Backdrop)) problems.Add($"{e.Id}: unknown backdrop '{l.Backdrop}' (use {string.Join(", ", EditionLook.Backdrops)})");
        if (!EditionLook.ScoreRails.Contains(l.ScoreRail)) problems.Add($"{e.Id}: unknown scoreRail '{l.ScoreRail}' (use {string.Join(", ", EditionLook.ScoreRails)})");
        if (!EditionLook.SoundPacks.Contains(l.Sounds)) problems.Add($"{e.Id}: unknown sounds '{l.Sounds}' (use {string.Join(", ", EditionLook.SoundPacks)})");
        foreach (var (token, value) in l.Colors ?? new Dictionary<string, string>())
        {
            if (!EditionLook.ColorTokens.Contains(token)) problems.Add($"{e.Id}: unknown colour '{token}'");
            if (!HexColor().IsMatch(value)) problems.Add($"{e.Id}: colour '{token}' must be a hex colour like #1b1f4a");
        }
        foreach (var a in e.AvatarArt)
        {
            if (!AvatarId().IsMatch(a.Id)) problems.Add($"{e.Id}: avatar id '{a.Id}' must be lowercase letters, digits and dashes");
            if (string.IsNullOrWhiteSpace(a.Emoji) || a.Emoji.Length > 16) problems.Add($"{e.Id}: avatar '{a.Id}' needs one emoji");
            if (string.IsNullOrWhiteSpace(a.Label) || a.Label.Length > 30) problems.Add($"{e.Id}: avatar '{a.Id}' needs a short label");
            if (!HexColor().IsMatch(a.Color)) problems.Add($"{e.Id}: avatar '{a.Id}' colour must be a hex colour");
        }
        if (e.Music.Count == 0) problems.Add($"{e.Id}: needs at least one song in \"music\"");
        if (e.Music.Count > 12) problems.Add($"{e.Id}: at most 12 songs");
        foreach (var s in e.Music) ValidateSong(e, s, problems);
    }

    private static void ValidateSong(Edition e, Song s, List<string> problems)
    {
        if (s.Bpm is < 40 or > 240) problems.Add($"{e.Id}: song '{s.Title}' bpm must be 40–240");
        var notes = (s.Notes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (notes.Length is 0 or > 500) problems.Add($"{e.Id}: song '{s.Title}' needs 1–500 notes");
        foreach (var n in notes.Where(n => !SongNote().IsMatch(n)).Take(3))
            problems.Add($"{e.Id}: song '{s.Title}' has a bad note '{n}' (use like E4:1, F#4:0.5 or -:2)");
    }

    private static void ValidateOccasions(Edition e, List<string> problems)
    {
        if (e.Occasions.Select(o => o.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != e.Occasions.Count) problems.Add($"{e.Id}: duplicate occasions");
        foreach (var o in e.Occasions)
        {
            if (o.Id is null || !AvatarId().IsMatch(o.Id)) problems.Add($"{e.Id}: occasion id '{o.Id}' must be lowercase letters, digits and dashes");
            if (string.IsNullOrWhiteSpace(o.Label) || string.IsNullOrWhiteSpace(o.Emoji) || string.IsNullOrWhiteSpace(o.Blurb)) problems.Add($"{e.Id}: occasion '{o.Id}' needs a label, emoji and blurb");
            foreach (var g in (o.Games ?? []).Where(g => !e.Games.Contains(g))) problems.Add($"{e.Id}: occasion '{o.Id}' lists '{g}', which isn't in the edition's games");
            if (o.FinaleSong is { } song) ValidateSong(e, song, problems);
        }
        // The default occasion is the edition as it is, so it can't change anything.
        if (e.Occasions.FirstOrDefault() is { } d && (d.Games is not null || d.Relaxed || d.FinaleSong is not null))
            problems.Add($"{e.Id}: the first occasion '{d.Id}' is the default and can't have games, relaxed timers or a song");
    }

    /// <summary>The first occasion tag that no edition has (a typo would hide the item from every party), or null.</summary>
    public string? UnknownOccasionTag(IEnumerable<string> tags) =>
        tags.Where(Occasion.IsTag).FirstOrDefault(t => !All.Any(e => e.Occasions.Any(o => o.Tag.Equals(t, StringComparison.OrdinalIgnoreCase))));

    [GeneratedRegex("^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")]
    private static partial Regex HexColor();
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,23}$")]
    private static partial Regex AvatarId();
    /// <summary>A note (C4, F#5…) or "-" for a rest, then ":" and 0.25–8 beats.</summary>
    [GeneratedRegex(@"^(?:[A-G]#?[1-7]|-):(?:[1-8](?:\.\d{1,2})?|0?\.(?:25|5|75))$")]
    private static partial Regex SongNote();

    private sealed record EditionFile(
        string Id, string Name, string Label, string Emoji, EditionCalendar? Calendar,
        AvatarArt[] Avatars, string[] Games, Dictionary<string, GameSkin>? Skins,
        Dictionary<string, string> Words, Dictionary<string, AwardText> Awards,
        string[] Missions, string[] QuickNotes, string[] Reactions,
        EditionLook? Look, Song[]? Music, Occasion[]? Occasions = null, AwardText[]? Cheers = null);
}
