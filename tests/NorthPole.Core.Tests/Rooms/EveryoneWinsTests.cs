using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>#247: a no-losers party. Scores stay hidden, nothing ranks anyone, and everyone gets an award.</summary>
public class EveryoneWinsTests
{
    private const string Cocoa = NorthPole.Core.Games.CocoaEstimates.CocoaEstimatesGame.GameId;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static JsonElement Tv(Room r) => JsonSerializer.SerializeToElement(r.HostView(), Web);
    private static JsonElement Phone(Room r, Guid p) => JsonSerializer.SerializeToElement(r.PlayerView(p), Web);
    private static List<string> News(Room r) => Tv(r).GetProperty("news").EnumerateArray().Select(n => n.GetProperty("text").GetString()!).ToList();

    private static Harness Party(Ending ending, params string[] names)
    {
        var content = new ListContent(Enumerable.Range(0, 20).Select(i => new ContentItem(Guid.NewGuid(), Cocoa, $"Q{i}", "100", [], null, [])).ToArray());
        var h = new Harness(content).WithPlayers(names);
        h.Room.MissionChance = 0;
        Assert.Null(h.Room.Configure(h.Players[0].Id, [Cocoa, Cocoa], null, ending: ending));
        return h;
    }

    /// <summary>Plays the current Cocoa round with the given guesses (the answer is 100) until results show.</summary>
    private static void PlayRound(Harness h, Dictionary<string, int> guesses)
    {
        for (var i = 0; i < 60 && h.Room.Stage != RoomStage.Playing; i++) h.Room.Advance(h.Players[0].Id);
        for (var q = 0; q < 50 && h.Room.Stage == RoomStage.Playing; q++)
        {
            foreach (var (name, value) in guesses) h.Act(h.P(name), "guess", new { value });
            h.Wait(1);
            h.Room.Advance(h.Players[0].Id);
        }
        Assert.Equal(RoomStage.RoundResults, h.Room.Stage);
    }

    [Fact]
    public void Only_the_host_chooses_and_only_in_the_lobby()
    {
        var h = Party(Ending.Podium, "Ann", "Ben", "Cat");
        Assert.Equal("podium", Tv(h.Room).GetProperty("ending").GetString());
        Assert.NotNull(h.Room.Configure(h.P("Ben").Id, null, null, ending: Ending.Everyone));
        Assert.Equal(Ending.Podium, h.Room.Ending);
        Assert.Null(h.Room.Configure(h.P("Ann").Id, null, null, ending: Ending.Everyone));
        Assert.Equal("everyone", Phone(h.Room, h.P("Cat").Id).GetProperty("ending").GetString());
        Assert.Null(h.Room.StartGame(h.P("Ann").Id));
        Assert.NotNull(h.Room.Configure(h.P("Ann").Id, null, null, ending: Ending.Podium));
        Assert.Equal(Ending.Everyone, h.Room.Ending);
    }

    [Fact]
    public void Scores_and_ranks_never_leave_the_server()
    {
        var h = Party(Ending.Everyone, "Ann", "Ben", "Cat");
        Assert.Null(h.Room.StartGame(h.P("Ann").Id));
        PlayRound(h, new() { ["Ann"] = 50, ["Ben"] = 100, ["Cat"] = 9000 });
        Assert.True(h.P("Ben").Score > 0); // still scored underneath, for game records

        var tv = Tv(h.Room);
        Assert.All(tv.GetProperty("players").EnumerateArray(), p =>
        {
            Assert.Equal(0, p.GetProperty("score").GetInt32());
            Assert.Equal(0, p.GetProperty("roundPoints").GetInt32());
        });
        // The TV's order is who joined first, not who's winning.
        Assert.Equal(h.Players.Select(p => p.Id), tv.GetProperty("ranking").EnumerateArray().Select(x => x.GetGuid()));
        foreach (var p in h.Players)
        {
            var you = Phone(h.Room, p.Id).GetProperty("you");
            Assert.Equal((0, 0, 0), (you.GetProperty("score").GetInt32(), you.GetProperty("rank").GetInt32(), you.GetProperty("roundPoints").GetInt32()));
        }
        Assert.DoesNotContain(News(h.Room), n => n.Contains("takes the lead") || n.Contains("rockets") || n.Contains("bagged"));
    }

    [Fact]
    public void Nothing_works_off_the_standings_no_gifts_bets_whispers_or_double_finale()
    {
        var h = Party(Ending.Everyone, "Ann", "Ben", "Cat", "Dee");
        h.Room.GiftChance = 1;
        Assert.Null(h.Room.StartGame(h.P("Ann").Id));
        PlayRound(h, new() { ["Ann"] = 100, ["Ben"] = 100, ["Cat"] = 9000, ["Dee"] = 9000 });
        Assert.DoesNotContain(h.Observer.Awards, a => a.Reason == "mystery-gift");
        Assert.NotNull(h.Room.PlaceBet(h.P("Ben").Id, h.P("Ann").Id));
        Assert.Equal(JsonValueKind.Null, Phone(h.Room, h.P("Ben").Id).GetProperty("surprises").GetProperty("bet").ValueKind);
        // No "you climbed to #2" or "you're 500 behind" whispers.
        var inbox = Phone(h.Room, h.P("Cat").Id).GetProperty("inbox");
        if (inbox.ValueKind == JsonValueKind.Array) Assert.DoesNotContain(inbox.EnumerateArray(), n => n.GetProperty("text").GetString()!.Contains('#') || n.GetProperty("text").GetString()!.Contains("behind"));
        // The last game is not "double points", and nothing says so.
        h.Room.Advance(h.P("Ann").Id);
        Assert.Equal(RoomStage.RoundIntro, h.Room.Stage);
        Assert.False(Tv(h.Room).GetProperty("finale").GetBoolean());
    }

    [Fact]
    public void Everyone_at_a_full_party_gets_a_different_award_and_nobody_gets_coal()
    {
        var names = Enumerable.Range(1, Room.MaxPlayers).Select(i => $"P{i}").ToArray();
        var h = Party(Ending.Everyone, names);
        Assert.Null(h.Room.SetGuest(h.P("P1").Id, h.P("P5").Id));
        Assert.Null(h.Room.StartGame(h.P("P1").Id));
        PlayRound(h, names.ToDictionary(n => n, n => n == "P2" ? 100 : 60));
        h.Room.EndGame(h.P("P1").Id);
        Assert.Equal(RoomStage.Finished, h.Room.Stage);

        var awards = Tv(h.Room).GetProperty("awards").EnumerateArray().ToList();
        Assert.Equal(Room.MaxPlayers, awards.Count);
        Assert.Equal(h.Players.Select(p => p.Id), awards.Select(a => a.GetProperty("player").GetProperty("id").GetGuid())); // one each, in join order
        Assert.Equal(awards.Count, awards.Select(a => a.GetProperty("title").GetString()).Distinct().Count());
        var christmas = EditionCatalog.Shared.Default;
        Assert.Equal(christmas.Awards["guest"].Title, awards[4].GetProperty("title").GetString()); // the guest's is theirs
        Assert.Equal(christmas.Awards["estimator"].Title, awards[1].GetProperty("title").GetString()); // earned, still earned
        Assert.DoesNotContain(awards, a => a.GetProperty("title").GetString() == christmas.Awards["dud"].Title);
        Assert.DoesNotContain(News(h.Room), n => n.Contains("wins", StringComparison.OrdinalIgnoreCase) && n.Contains("points"));
    }

    [Fact]
    public void A_podium_party_is_unchanged_at_most_six_awards_and_a_winner()
    {
        var names = Enumerable.Range(1, 10).Select(i => $"P{i}").ToArray();
        var h = Party(Ending.Podium, names);
        h.Room.GiftChance = 0;
        Assert.Null(h.Room.StartGame(h.P("P1").Id));
        PlayRound(h, names.ToDictionary(n => n, n => n == "P2" ? 100 : 60));
        Assert.True(Tv(h.Room).GetProperty("players").EnumerateArray().Any(p => p.GetProperty("score").GetInt32() > 0));
        h.Room.EndGame(h.P("P1").Id);
        Assert.InRange(Tv(h.Room).GetProperty("awards").GetArrayLength(), 1, 6);
    }

    [Fact]
    public void The_way_it_ends_survives_a_restart()
    {
        var h = Party(Ending.Everyone, "Ann", "Ben", "Cat");
        var back = Room.Restore(h.Room.ExportState(), GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent());
        Assert.Equal(Ending.Everyone, back.Ending);
        Assert.Equal(Ending.Podium, Room.Restore(h.Room.ExportState() with { PartyEnding = Ending.Podium }, GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent()).Ending);
    }

    [Fact]
    public void A_no_losers_party_shows_no_defending_champion()
    {
        var h = Party(Ending.Podium, "Ann", "Ben");
        var bo = Guid.NewGuid();
        h.Room.SetProfile(h.P("Ben").Id, bo);
        h.Room.SetChampions([new Champion("christmas", bo, new DateTimeOffset(2025, 12, 25, 22, 0, 0, TimeSpan.Zero))]);
        Assert.NotEqual(JsonValueKind.Null, Tv(h.Room).GetProperty("champion").ValueKind);
        Assert.Null(h.Room.Configure(h.P("Ann").Id, null, null, ending: Ending.Everyone));
        Assert.Equal(JsonValueKind.Null, Tv(h.Room).GetProperty("champion").ValueKind);
    }

    [Fact]
    public void The_awards_as_given_are_there_to_save_once_the_party_ends()
    {
        var h = Party(Ending.Everyone, "Ann", "Ben", "Cat");
        Assert.Empty(h.Room.GivenAwards);
        Assert.Null(h.Room.StartGame(h.P("Ann").Id));
        PlayRound(h, new() { ["Ann"] = 60, ["Ben"] = 100, ["Cat"] = 60 });
        Assert.Empty(h.Room.GivenAwards); // not until the end
        h.Room.EndGame(h.P("Ann").Id);
        var given = h.Room.GivenAwards;
        Assert.Equal(h.Players.Select(p => p.Id), given.Select(a => a.PlayerId));
        var tv = Tv(h.Room).GetProperty("awards").EnumerateArray().Select(a => a.GetProperty("title").GetString()).ToList();
        Assert.Equal(tv, given.Select(a => a.Title));
    }
}
