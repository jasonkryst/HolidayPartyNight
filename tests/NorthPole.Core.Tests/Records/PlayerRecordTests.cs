using NorthPole.Api.Persistence;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using static NorthPole.Api.Persistence.PlayerRecord;

namespace NorthPole.Core.Tests.Records;

/// <summary>"My record": what a phone sees about its own past parties.</summary>
public class PlayerRecordTests
{
    private const string Quiz = "reindeer-quiz", Take = "hot-take";
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
    private readonly Guid _me = Guid.NewGuid(), _bo = Guid.NewGuid(), _cy = Guid.NewGuid();
    private readonly List<Party> _parties = [];
    private readonly List<Seat> _seats = [];
    private readonly List<Round> _rounds = [];
    private readonly List<RoundPoints> _points = [];

    /// <summary>A party a day; every player's points for each game, best total first.</summary>
    private Guid Add(string edition, string[] games, params (Guid Who, int[] Points)[] players)
    {
        var at = Start.AddDays(_parties.Count);
        var id = Guid.NewGuid();
        _parties.Add(new Party(id, edition, at.AddHours(1)));
        for (var r = 0; r < games.Length; r++) _rounds.Add(new Round(id, r, games[r], at.AddMinutes(r * 5)));
        foreach (var (who, pts) in players)
        {
            var seat = Guid.NewGuid();
            _seats.Add(new Seat(id, seat, who, pts.Sum(), players.Count(o => o.Points.Sum() > pts.Sum()) + 1, at.AddMinutes(-5)));
            for (var r = 0; r < games.Length; r++) if (pts[r] > 0) _points.Add(new RoundPoints(id, seat, r, games[r], pts[r]));
        }
        return id;
    }

    private View Record(Guid? who = null) => Build(who ?? _me, _parties, _seats, _rounds, _points, GameCatalog.CreateDefault(), EditionCatalog.Shared);
    private GameLine Line(string game, Guid? who = null) => Record(who).Games!.Single(g => g.Id == game);

    [Fact]
    public void Someone_who_has_never_finished_a_party_has_an_empty_record()
    {
        Assert.Equal(new View(0), Record());
        Add("party-night", [Quiz], (_bo, [100]));
        Assert.Equal(new View(0), Record());
    }

    [Fact]
    public void Totals_editions_and_recent_parties()
    {
        Add("christmas", [Quiz, Take], (_me, [500, 200]), (_bo, [100, 100]));
        Add("party-night", [Quiz, Take], (_me, [100, 300]), (_bo, [900, 0]));
        Add("party-night", [Quiz], (_me, [50]), (_bo, [60]), (_cy, [70]));
        var r = Record();
        Assert.Equal((3, 1, 3, 1150, 700), (r.Parties, r.Wins, r.Podiums, r.Points, r.BestScore));
        Assert.Equal([("party-night", 2, 0, 400), ("christmas", 1, 1, 700)], r.Editions!.Select(e => (e.Id, e.Parties, e.Wins, e.BestScore)));
        Assert.Equal([3, 2, 1], r.Recent!.Select(p => p.Rank)); // newest first
        Assert.Equal([50, 300, 500], r.Recent!.Select(p => p.Top!.Points));
    }

    [Fact]
    public void Games_show_plays_average_and_best_and_a_blank_round_counts()
    {
        Add("party-night", [Quiz, Quiz], (_me, [300, 0]), (_bo, [10, 10]));
        Add("party-night", [Quiz], (_me, [600]), (_bo, [10]));
        var quiz = Line(Quiz);
        Assert.Equal((3, 300, 600), (quiz.Plays, quiz.Average, quiz.Best));
    }

    [Fact]
    public void Games_are_named_as_the_player_last_knew_them()
    {
        Add("christmas", [Quiz], (_me, [10]));
        Add("party-night", [Quiz], (_me, [10]));
        var info = GameCatalog.CreateDefault().Info(Quiz);
        Assert.Equal(EditionCatalog.Shared.Get("party-night").Skin(info).Name, Line(Quiz).Name);
        Assert.Equal(EditionCatalog.Shared.Get("christmas").Skin(info).Name, Record().Recent![1].Top!.Name);
    }

    [Fact]
    public void Ranks_need_enough_plays_and_someone_to_compare_with()
    {
        for (var i = 0; i < PlaysToRank - 1; i++) Add("party-night", [Quiz], (_me, [100]), (_bo, [300]));
        Assert.Null(Line(Quiz).Rank);
        Add("party-night", [Quiz], (_me, [100])); // I have three plays now, Bo only two
        Assert.Equal((null, null), (Line(Quiz).Rank, Line(Quiz).Of));
        Add("party-night", [Quiz], (_me, [100]), (_bo, [300]), (_cy, [9000]));
        Assert.Equal((2, 2), (Line(Quiz).Rank, Line(Quiz).Of)); // Cy's one lucky round isn't ranked
    }

    [Fact]
    public void Equal_averages_share_a_place()
    {
        for (var i = 0; i < PlaysToRank; i++) Add("party-night", [Quiz], (_me, [100]), (_bo, [100]), (_cy, [50]));
        Assert.Equal((1, 1, 3), (Line(Quiz).Rank, Line(Quiz, _bo).Rank, Line(Quiz, _cy).Rank));
    }

    [Fact]
    public void Rounds_missed_by_arriving_late_or_leaving_early_do_not_count()
    {
        var id = Add("party-night", [Quiz, Quiz, Quiz], (_me, [0, 200, 100]));
        var i = _seats.FindIndex(s => s.GameId == id);
        _seats[i] = _seats[i] with { JoinedAt = Start.AddMinutes(2) }; // during the first round
        Assert.Equal((2, 150), (Line(Quiz).Plays, Line(Quiz).Average));

        _points.RemoveAll(p => p.Round == 2);
        _seats[i] = _seats[i] with { Rank = null }; // gone before the end
        Assert.Equal((1, 200), (Line(Quiz).Plays, Line(Quiz).Average));
        Assert.Equal((1, 0, 0), (Record().Parties, Record().Wins, Record().Podiums));
    }

    [Fact]
    public void Two_seats_at_one_party_are_one_party()
    {
        var id = Add("party-night", [Quiz], (_me, [400]), (_bo, [500]));
        _seats.Add(new Seat(id, Guid.NewGuid(), _me, 50, 3, Start));
        var r = Record();
        Assert.Equal((1, 400, 1), (r.Parties, r.Points, r.Podiums));
    }

    [Fact]
    public void Retired_games_and_editions_do_not_break_it()
    {
        Add("no-such-edition", ["no-such-game", Quiz], (_me, [9000, 10]));
        var r = Record();
        Assert.Equal([Quiz], r.Games!.Select(g => g.Id));
        Assert.Equal(10, r.Recent!.Single().Top!.Points);
    }

    [Fact]
    public void Only_the_last_parties_are_listed_and_only_numbers_about_others()
    {
        for (var i = 0; i < RecentParties + 5; i++) Add("party-night", [Quiz], (_me, [100]), (_bo, [200]));
        var r = Record();
        Assert.Equal((RecentParties + 5, RecentParties), (r.Parties, r.Recent!.Count));
        var json = System.Text.Json.JsonSerializer.Serialize(r);
        foreach (var id in _seats.SelectMany(s => new[] { s.ProfileId, s.PlayerId, s.GameId }).Distinct()) Assert.DoesNotContain(id.ToString(), json);
    }

    [Fact]
    public void A_game_played_before_a_rename_shows_its_new_name()
    {
        // Rounds are saved by game id, so the renamed game (#203) keeps its history.
        Add("christmas", ["fibbing-elves"], (_me, [500]), (_bo, [250]));
        var line = Line("fibbing-elves");
        Assert.Equal(("Tinsel Tales", 1, 500), (line.Name, line.Plays, line.Best));
    }

    [Fact]
    public void A_saved_game_that_no_longer_exists_is_left_out_of_the_record()
    {
        Add("christmas", ["retired-game", Quiz], (_me, [500, 100]), (_bo, [250, 50]));
        Assert.Equal([Quiz], Record().Games!.Select(g => g.Id));
    }

    // ---------------------------------------------------------------- no-losers parties (#247)

    /// <summary>A no-losers party: scores kept, but nobody was given a place.</summary>
    private Guid AddEveryone(string[] games, params (Guid Who, int[] Points)[] players)
    {
        var id = Add("christmas", games, players);
        var i = _parties.FindIndex(p => p.Id == id);
        _parties[i] = _parties[i] with { Everyone = true };
        for (var s = 0; s < _seats.Count; s++) if (_seats[s].GameId == id) _seats[s] = _seats[s] with { Rank = null };
        return id;
    }

    [Fact]
    public void A_no_losers_party_counts_as_a_party_but_never_a_win_or_podium()
    {
        AddEveryone([Quiz], (_me, [900]), (_bo, [100]));
        var r = Record();
        Assert.Equal((1, 0, 0), (r.Parties, r.Wins, r.Podiums));
        var recent = Assert.Single(r.Recent!);
        Assert.True(recent.Everyone);
        Assert.Null(recent.Rank);
        Assert.Equal(900, recent.Score); // their own record still has their points
    }

    [Fact]
    public void In_a_no_losers_party_a_round_without_points_still_counts_as_played()
    {
        AddEveryone([Quiz, Quiz], (_me, [0, 300]), (_bo, [100, 100]));
        var quiz = Line(Quiz);
        Assert.Equal(2, quiz.Plays);
        Assert.Equal(150, quiz.Average);
    }

    // ---------------------------------------------------------------- certificates (#239)

    [Fact]
    public void A_recent_party_carries_their_name_and_awards_for_a_certificate()
    {
        var id = Add("christmas", [Quiz], (_me, [900]), (_bo, [100]));
        var i = _seats.FindIndex(s => s.GameId == id && s.ProfileId == _me);
        _seats[i] = _seats[i] with { Name = "Grandma" };
        var mySeat = _seats[i].PlayerId;
        var boSeat = _seats.Single(s => s.GameId == id && s.ProfileId == _bo).PlayerId;
        // A second seat for me (the phone rejoined), with the guest-of-honor award on it.
        var again = Guid.NewGuid();
        _seats.Add(new Seat(id, again, _me, 0, null, Start, "Grandma"));
        SeatAward[] awards =
        [
            new(id, mySeat, "🧠", "Walking Encyclopedia", "Most quiz answers right."),
            new(id, again, "👑", "Guest of Honor", "The brightest star on the tree tonight."),
            new(id, boSeat, "🎯", "Deadeye Delivery", "Best aim down the chimney."),
        ];
        var recent = Assert.Single(Build(_me, _parties, _seats, _rounds, _points, GameCatalog.CreateDefault(), EditionCatalog.Shared, awards).Recent!);
        Assert.Equal("Grandma", recent.Name);
        Assert.Equal(new[] { "Walking Encyclopedia", "Guest of Honor" }, recent.Awards!.Select(a => a.Title));
        Assert.DoesNotContain(recent.Awards!, a => a.Title == "Deadeye Delivery"); // Bo's, not mine
    }

    [Fact]
    public void A_party_without_an_award_has_none_to_print()
    {
        Add("christmas", [Quiz], (_me, [100]), (_bo, [900]));
        Assert.Empty(Record().Recent!.Single().Awards!);
    }
}
