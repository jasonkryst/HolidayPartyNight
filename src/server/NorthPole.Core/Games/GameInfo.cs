namespace NorthPole.Core.Games;

/// <summary>Static description of a mini-game, shown in the lobby and on the round intro screen.</summary>
public sealed record GameInfo(
    string Id,
    string Name,
    string Icon,
    string Tagline,
    IReadOnlyList<string> HowTo,
    int MinPlayers = 1,
    int ApproxMinutes = 4,
    bool UsesContent = true,
    bool NeedsGuest = false,
    bool NeedsFacts = false)
{
    /// <summary>
    /// What the game is, without any edition's theme ("Trivia quiz"), for admin pages that span
    /// editions. Each edition dresses it up with its own name (Reindeer Quiz, Quick Quiz…).
    /// </summary>
    public GameKind Kind { get; init; } = new(Name, Icon);

    /// <summary>
    /// Which of the game's built-in art styles the TV and phones draw (see <see cref="GameCatalog.ArtStyles"/>);
    /// null = the game's first (Christmas) style. Editions pick one in their skin.
    /// </summary>
    public string? Art { get; init; }
}

/// <summary>How much content one play of a game uses.</summary>
public sealed record ContentNeed(string Type, int Count);

/// <summary>A game's edition-neutral name and icon.</summary>
public sealed record GameKind(string Name, string Icon);

/// <summary>
/// A number an admin can tune per game (rounds, timers). Timers are in seconds and the
/// room's Pace still scales them. Min 0 can mean "automatic" where the label says so.
/// </summary>
public sealed record GameSetting(string Key, string Label, int Default, int Min, int Max, string Unit = "");
