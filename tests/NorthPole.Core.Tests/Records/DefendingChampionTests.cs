using NorthPole.Api.Persistence;
using static NorthPole.Api.Persistence.DefendingChampion;

namespace NorthPole.Core.Tests.Records;

/// <summary>#240: which past winner, if any, is tonight's defending champion.</summary>
public class DefendingChampionTests
{
    private readonly Guid _ann = Guid.NewGuid(), _bo = Guid.NewGuid(), _cy = Guid.NewGuid(), _di = Guid.NewGuid(), _ed = Guid.NewGuid();
    private readonly List<PastParty> _parties = [];
    private readonly List<PastSeat> _seats = [];

    /// <summary>A finished party: the first profile won, the rest follow.</summary>
    private void Party(string edition, int year, params Guid[] ranked)
    {
        var id = Guid.NewGuid();
        _parties.Add(new PastParty(id, edition, new DateTimeOffset(year, 12, 25, 22, 0, 0, TimeSpan.Zero)));
        for (var i = 0; i < ranked.Length; i++) _seats.Add(new PastSeat(id, ranked[i], i + 1));
    }

    private IReadOnlyList<NorthPole.Core.Rooms.Champion> Tonight(params Guid[] here) => Find(here, _parties, _seats);

    [Fact]
    public void Last_years_winner_is_back_with_the_family()
    {
        Party("christmas", 2025, _bo, _ann, _cy);
        var c = Assert.Single(Tonight(_ann, _bo, _cy));
        Assert.Equal(("christmas", _bo, 2025), (c.Edition, c.ProfileId, c.WonAt.Year));
    }

    [Fact]
    public void The_most_recent_family_party_counts()
    {
        Party("christmas", 2024, _ann, _bo);
        Party("christmas", 2025, _cy, _bo, _ann);
        Assert.Equal(_cy, Assert.Single(Tonight(_ann, _bo, _cy)).ProfileId);
    }

    [Fact]
    public void If_the_last_winner_is_missing_an_older_win_never_stands_in()
    {
        Party("christmas", 2024, _ann, _bo);
        Party("christmas", 2025, _cy, _bo, _ann);
        Assert.Empty(Tonight(_ann, _bo)); // Cy won last time and isn't here
    }

    [Fact]
    public void A_party_with_only_one_of_tonights_phones_is_another_family()
    {
        Party("christmas", 2025, _ann, _di, _ed); // Ann's work party
        Assert.Empty(Tonight(_ann, _bo));
    }

    [Fact]
    public void Another_familys_later_party_does_not_hide_ours()
    {
        Party("christmas", 2024, _bo, _ann, _cy);
        Party("christmas", 2025, _ann, _di, _ed); // only Ann from tonight
        Assert.Equal(_bo, Assert.Single(Tonight(_ann, _bo, _cy)).ProfileId);
    }

    [Fact]
    public void Each_edition_has_its_own_champion()
    {
        Party("christmas", 2025, _ann, _bo);
        Party("party-night", 2026, _bo, _ann);
        var champions = Tonight(_ann, _bo).ToDictionary(c => c.Edition, c => c.ProfileId);
        Assert.Equal(_ann, champions["christmas"]);
        Assert.Equal(_bo, champions["party-night"]);
    }

    [Fact]
    public void A_tie_at_the_top_has_no_single_champion()
    {
        var id = Guid.NewGuid();
        _parties.Add(new PastParty(id, "christmas", new DateTimeOffset(2025, 12, 25, 22, 0, 0, TimeSpan.Zero)));
        _seats.AddRange([new PastSeat(id, _ann, 1), new PastSeat(id, _bo, 1), new PastSeat(id, _cy, 3)]);
        Assert.Empty(Tonight(_ann, _bo, _cy));
    }

    [Fact]
    public void A_winner_who_rejoined_on_a_second_seat_is_still_one_champion()
    {
        var id = Guid.NewGuid();
        _parties.Add(new PastParty(id, "christmas", new DateTimeOffset(2025, 12, 25, 22, 0, 0, TimeSpan.Zero)));
        _seats.AddRange([new PastSeat(id, _ann, 1), new PastSeat(id, _ann, null), new PastSeat(id, _bo, 2)]);
        Assert.Equal(_ann, Assert.Single(Tonight(_ann, _bo)).ProfileId);
    }

    [Fact]
    public void No_history_or_no_ranks_means_no_champion()
    {
        Assert.Empty(Tonight(_ann, _bo));
        var id = Guid.NewGuid();
        _parties.Add(new PastParty(id, "christmas", new DateTimeOffset(2025, 12, 25, 22, 0, 0, TimeSpan.Zero)));
        _seats.AddRange([new PastSeat(id, _ann, null), new PastSeat(id, _bo, null)]);
        Assert.Empty(Tonight(_ann, _bo));
    }
}
