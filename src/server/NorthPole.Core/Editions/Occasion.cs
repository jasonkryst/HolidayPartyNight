namespace NorthPole.Core.Editions;

/// <summary>
/// What the party is for (Birthday, Snow Day…), within one edition: a content tilt plus small extras.
/// An edition's first occasion is its default and changes nothing. The others prefer content tagged
/// <c>occasion:&lt;id&gt;</c>, then use untagged content; content tagged only for other occasions never shows up.
/// </summary>
/// <param name="Games">The line-up to start with, in order; null = the edition's own.</param>
/// <param name="Relaxed">Timers always run at the Relaxed pace (Snow Day: young players).</param>
/// <param name="FinaleSong">A tune the TV plays at the podium.</param>
/// <param name="FamilyFacts">The host can add family facts in the lobby, for the Family Tree quiz.</param>
/// <param name="PauseTitle">What the pause screen says instead of the edition's "pauseTitle".</param>
/// <param name="Predictions">While paused, the host can have everyone predict the big game's final score.</param>
public sealed record Occasion(
    string Id, string Label, string Emoji, string Blurb,
    IReadOnlyList<string>? Games = null, bool Relaxed = false, Song? FinaleSong = null, bool FamilyFacts = false,
    string? PauseTitle = null, bool Predictions = false)
{
    public const string TagPrefix = "occasion:";

    /// <summary>The content tag that marks an item as written for this occasion.</summary>
    public string Tag => TagPrefix + Id;

    public static bool IsTag(string tag) => tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase);
}
