using NorthPole.Core.Content;

namespace NorthPole.Core.Tests.Games;

public class SeedOfferTests
{
    private static SeedContent.SeedPack Pack(string pack, string game) => SeedContent.Packs.Single(p => p.Pack == pack && p.GameType == game);

    [Fact]
    public void A_new_database_gets_every_item()
    {
        var pack = Pack("party-night", "reindeer-quiz");
        Assert.Equal(pack.Items.Count, SeedOffer.ToAdd(pack, null, packSeeded: false, existing: []).Count);
    }

    [Fact]
    public void An_older_database_gets_only_the_items_added_since_and_not_the_ones_an_admin_deleted()
    {
        var pack = Pack("party-night", "reindeer-quiz");
        var legacy = SeedOffer.LegacySizes["party-night/reindeer-quiz"];
        Assert.True(pack.Items.Count > legacy, "this pack grew since v1.12.0");
        // The admin deleted item 0 long ago; items 1.. are still there.
        var existing = pack.Items.Take(legacy).Skip(1).Select(i => i.Id).ToList();
        var add = SeedOffer.ToAdd(pack, null, packSeeded: true, existing);
        Assert.Equal(pack.Items.Skip(legacy).Select(i => i.Id), add.Select(i => i.Id));
        Assert.DoesNotContain(pack.Items[0].Id, add.Select(i => i.Id));
    }

    [Fact]
    public void Once_recorded_nothing_offered_comes_back_and_new_items_still_arrive()
    {
        var pack = Pack("party-night", "would-you-rather");
        var offered = pack.Items.Take(pack.Items.Count - 2).Select(i => i.Id).ToList();
        var add = SeedOffer.ToAdd(pack, offered, packSeeded: true, existing: []); // everything offered was deleted
        Assert.Equal(pack.Items.TakeLast(2).Select(i => i.Id), add.Select(i => i.Id));
        Assert.Empty(SeedOffer.ToAdd(pack, pack.Items.Select(i => i.Id).ToList(), true, []));
    }

    [Fact]
    public void Legacy_sizes_never_exceed_the_packs_and_items_are_only_appended()
    {
        foreach (var (key, size) in SeedOffer.LegacySizes)
        {
            var parts = key.Split('/');
            var pack = SeedContent.Packs.SingleOrDefault(p => p.Pack == parts[0] && p.GameType == parts[1]);
            Assert.True(pack is not null, $"{key} pack is missing: packs are never removed");
            Assert.True(pack!.Items.Count >= size, $"{key} shrank from {size} to {pack.Items.Count}: only append to a pack");
        }
    }
}
