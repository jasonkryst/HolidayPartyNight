using NorthPole.Core.Editions;

namespace NorthPole.Core.Content;

/// <summary>
/// One piece of game content (a question, prompt, fact...). The meaning of each field
/// depends on the game type; see docs/adding-a-game.md and each game's class docs.
/// </summary>
public sealed record ContentItem(
    Guid Id,
    string GameType,
    string Prompt,
    string? Answer,
    IReadOnlyList<string> Alternates,
    string? Note,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string>? Editions = null)
{
    /// <summary>Which editions may use this item. Empty means every edition.</summary>
    public IReadOnlyList<string> Editions { get; init; } = Editions ?? [];

    /// <summary>Tags about the subject ("science", "emoji"), without the occasion tags.</summary>
    public IEnumerable<string> Topics => Tags.Where(t => !Occasion.IsTag(t));

    /// <summary>Written for this occasion.</summary>
    public bool IsFor(Occasion? occasion) => occasion is not null && Tags.Contains(occasion.Tag, StringComparer.OrdinalIgnoreCase);

    /// <summary>May be used at this occasion: written for it, or not tied to any occasion.</summary>
    public bool Fits(Occasion? occasion) => IsFor(occasion) || !Tags.Any(Occasion.IsTag);

    public bool In(string edition) => Editions.Count == 0 || Editions.Contains(edition, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Supplies enabled content for a game type. Must be fast and synchronous (called inside the room lock).</summary>
public interface IContentSource
{
    IReadOnlyList<ContentItem> GetItems(string gameType);
}
