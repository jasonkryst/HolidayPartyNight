namespace NorthPole.Core.Content;

/// <summary>
/// Which built-in items a database should get. Every item is offered once: new items reach existing
/// databases, and an item an admin deleted is never added back.
/// </summary>
public static class SeedOffer
{
    /// <summary>
    /// Pack sizes in v1.12.0, the last version that only remembered "this pack was seeded". A database
    /// seeded back then has been offered (at most) these first items; anything after them is new.
    /// Items are only ever appended to a pack, so their positions, and so their ids, are stable.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> LegacySizes = new Dictionary<string, int>
    {
        ["christmas/cocoa-estimates"] = 16,
        ["christmas/fibbing-elves"] = 20,
        ["christmas/gift-auction"] = 24,
        ["christmas/hot-take"] = 30,
        ["christmas/merry-minds"] = 26,
        ["christmas/naughty-or-nice"] = 32,
        ["christmas/odd-elf-out"] = 28,
        ["party-night/cocoa-estimates"] = 12,
        ["party-night/fibbing-elves"] = 12,
        ["party-night/gift-auction"] = 10,
        ["party-night/hot-take"] = 60,
        ["party-night/merry-minds"] = 14,
        ["party-night/naughty-or-nice"] = 15,
        ["party-night/odd-elf-out"] = 14,
        ["party-night/reindeer-quiz"] = 20,
        ["party-night/secret-santa"] = 12,
        ["party-night/sketchy-santa"] = 24,
        ["party-night/sleigh-sort"] = 8,
        ["party-night/ticker-facts"] = 18,
        ["party-night/would-you-rather"] = 60,
        ["christmas/reindeer-quiz"] = 50,
        ["christmas/secret-santa"] = 24,
        ["christmas/sketchy-santa"] = 42,
        ["christmas/sleigh-sort"] = 16,
        ["christmas/ticker-facts"] = 30,
        ["christmas/ticker-interviews"] = 38,
        ["christmas/would-you-rather"] = 30,
    };

    /// <summary>The items already offered to a database that recorded only "pack seeded" (before item tracking).</summary>
    public static IEnumerable<Guid> LegacyOffered(SeedContent.SeedPack pack) =>
        pack.Items.Take(LegacySizes.TryGetValue($"{pack.Pack}/{pack.GameType}", out var n) ? n : pack.Items.Count).Select(i => i.Id);

    /// <summary>
    /// The pack's items to add now: never offered before and not already in the database.
    /// <paramref name="offered"/> is the recorded list; null with <paramref name="packSeeded"/> means an
    /// older database (see <see cref="LegacySizes"/>); null without it means a pack seen for the first time.
    /// </summary>
    public static IReadOnlyList<ContentItem> ToAdd(SeedContent.SeedPack pack, IReadOnlyCollection<Guid>? offered, bool packSeeded, IReadOnlyCollection<Guid> existing)
    {
        var done = offered?.ToHashSet() ?? (packSeeded ? LegacyOffered(pack).ToHashSet() : []);
        return pack.Items.Where(i => !done.Contains(i.Id) && !existing.Contains(i.Id)).ToList();
    }
}
