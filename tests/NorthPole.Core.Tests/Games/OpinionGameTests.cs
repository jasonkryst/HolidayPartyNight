using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Games.HotTake;
using NorthPole.Core.Games.WouldYouRather;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Games;

public class HotTakeTests
{
    private static ListContent Takes(int n) => new(Enumerable.Range(0, n).Select(i =>
        new ContentItem(Guid.NewGuid(), HotTakeGame.GameId, $"Take {i}", null, [], "An aside", [])).ToArray());

    [Fact]
    public void Closest_prediction_of_the_average_scores_most()
    {
        var h = new Harness(Takes(3)).WithPlayers("Ann", "Bo", "Cy", "Di").StartGame(HotTakeGame.GameId);
        Assert.Equal("rate", h.Phase);
        // Ratings 2, 4, 6, 10: the average is 5.5.
        h.Act(h.P("Ann"), "take", new { rating = 2, prediction = 5.5 });  // exact
        h.Act(h.P("Bo"), "take", new { rating = 4, prediction = 7 });     // 1.5 off
        h.Act(h.P("Cy"), "take", new { rating = 6, prediction = "3" });   // 2.5 off
        Assert.Equal("rate", h.Phase);
        h.Act(h.P("Di"), "take", new { rating = 10, prediction = 0 });    // 5.5 off
        Assert.Equal("reveal", h.Phase);

        Assert.Equal(HotTakeGame.ExactPoints + HotTakeGame.ClosestPoints, h.P("Ann").Score);
        Assert.Equal(350, h.P("Bo").Score);
        Assert.Equal(250, h.P("Cy").Score);
        Assert.Equal(0, h.P("Di").Score);

        var round = h.HostRound();
        Assert.Equal(5.5, round.GetProperty("average").GetDouble());
        Assert.Equal("An aside", round.GetProperty("note").GetString());
        Assert.Equal("Di", round.GetProperty("hottest").GetProperty("name").GetString()); // 10 vs 5.5
        Assert.Equal(["Ann", "Bo", "Cy", "Di"], round.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("player").GetProperty("name").GetString()));
        var mine = h.PlayerRound(h.P("Ann"));
        Assert.True(mine.GetProperty("closest").GetBoolean());
        Assert.Equal(2, mine.GetProperty("myRating").GetInt32());
    }

    [Fact]
    public void Ties_for_closest_both_get_the_bonus_and_late_changes_count()
    {
        var h = new Harness(Takes(3)).WithPlayers("Ann", "Bo").StartGame(HotTakeGame.GameId);
        h.Act(h.P("Ann"), "take", new { rating = 10, prediction = 1 });
        h.Act(h.P("Ann"), "take", new { rating = 4, prediction = 6 });   // changed their mind before everyone was in
        h.Act(h.P("Bo"), "take", new { rating = 6, prediction = 4 });    // average 5: both 1 off
        Assert.Equal(400 + HotTakeGame.ClosestPoints, h.P("Ann").Score);
        Assert.Equal(400 + HotTakeGame.ClosestPoints, h.P("Bo").Score);
        Assert.Equal(JsonValueKind.Null, h.HostRound().GetProperty("hottest").ValueKind); // nobody stands out with two players
    }

    [Fact]
    public void Nonsense_is_ignored_and_the_timer_moves_on_without_everyone()
    {
        var h = new Harness(Takes(3)).WithPlayers("Ann", "Bo").StartGame(HotTakeGame.GameId);
        h.Act(h.P("Ann"), "take", new { rating = 11, prediction = 5 });
        h.Act(h.P("Ann"), "take", new { rating = 5, prediction = -1 });
        h.Act(h.P("Ann"), "take", new { rating = "hot", prediction = 5 });
        h.Act(h.P("Ann"), "take", new { rating = 5 });
        Assert.Equal(JsonValueKind.Null, h.PlayerRound(h.P("Ann")).GetProperty("myRating").ValueKind);
        h.Act(h.P("Ann"), "take", new { rating = 7, prediction = 7 });
        h.Wait(HotTakeGame.Tunables[1].Default + 1);
        Assert.Equal("reveal", h.Phase);
        Assert.Equal(HotTakeGame.ExactPoints + HotTakeGame.ClosestPoints, h.P("Ann").Score); // alone: the average is their own 7
        Assert.Equal(0, h.P("Bo").Score);
        h.Wait(HotTakeGame.RevealSeconds + 1);
        Assert.Equal("rate", h.Phase);
        Assert.Equal(1, h.HostRound().GetProperty("index").GetInt32());
    }

    [Theory]
    [InlineData(0, 500)]
    [InlineData(0.25, 480)]
    [InlineData(1.5, 350)]
    [InlineData(4.9, 10)]
    [InlineData(5, 0)]
    [InlineData(9, 0)]
    public void Points_fall_off_with_distance(double error, int points) => Assert.Equal(points, HotTakeGame.PointsFor(error));
}

public class WouldYouRatherTests
{
    private static ListContent Dilemmas(int n) => new(Enumerable.Range(0, n).Select(i =>
        new ContentItem(Guid.NewGuid(), WouldYouRatherGame.GameId, $"Fly {i}", $"Swim {i}", [], null, [])).ToArray());

    [Fact]
    public void Calling_the_majority_scores_and_knowing_you_lost_scores_more()
    {
        var h = new Harness(Dilemmas(3)).WithPlayers("Ann", "Bo", "Cy").StartGame(WouldYouRatherGame.GameId);
        Assert.Equal("choose", h.Phase);
        var options = h.HostRound().GetProperty("options").EnumerateArray().Select(o => o.GetString()!).ToList();
        Assert.Equal(options[0].Replace("Fly", "Swim"), options[1]);
        h.Act(h.P("Ann"), "vote", new { pick = 0, predict = 0 });  // with the crowd, called it
        h.Act(h.P("Bo"), "vote", new { pick = 0, predict = 1 });   // wrong
        h.Act(h.P("Cy"), "vote", new { pick = 1, predict = 0 });   // outvoted, and knew it
        Assert.Equal("reveal", h.Phase);
        Assert.Equal(WouldYouRatherGame.CorrectPoints, h.P("Ann").Score);
        Assert.Equal(0, h.P("Bo").Score);
        Assert.Equal(WouldYouRatherGame.CorrectPoints + WouldYouRatherGame.SelfAwarePoints, h.P("Cy").Score);
        Assert.Equal(0, h.HostRound().GetProperty("majority").GetInt32());
        var cy = h.PlayerRound(h.P("Cy"));
        Assert.True(cy.GetProperty("selfAware").GetBoolean());
        Assert.Equal([2, 1], cy.GetProperty("counts").EnumerateArray().Select(c => c.GetInt32()));
    }

    [Fact]
    public void A_tie_pays_everyone_who_voted()
    {
        var h = new Harness(Dilemmas(3)).WithPlayers("Ann", "Bo").StartGame(WouldYouRatherGame.GameId);
        h.Act(h.P("Ann"), "vote", new { pick = 0, predict = 0 });
        h.Act(h.P("Bo"), "vote", new { pick = 1, predict = 0 });
        Assert.Equal(-1, h.HostRound().GetProperty("majority").GetInt32());
        Assert.Equal(WouldYouRatherGame.TiePoints, h.P("Ann").Score);
        Assert.Equal(WouldYouRatherGame.TiePoints, h.P("Bo").Score);
    }

    [Fact]
    public void Nonsense_is_ignored_and_the_secret_stays_secret_until_the_reveal()
    {
        var h = new Harness(Dilemmas(3)).WithPlayers("Ann", "Bo").StartGame(WouldYouRatherGame.GameId);
        h.Act(h.P("Ann"), "vote", new { pick = 2, predict = 0 });
        h.Act(h.P("Ann"), "vote", new { pick = 0 });
        h.Act(h.P("Ann"), "vote", new { pick = "a", predict = "b" });
        Assert.Equal(JsonValueKind.Null, h.PlayerRound(h.P("Ann")).GetProperty("myPick").ValueKind);
        h.Act(h.P("Ann"), "vote", new { pick = 1, predict = 1 });
        // Nobody sees how anyone voted before the reveal.
        Assert.Equal(JsonValueKind.Null, h.HostRound().GetProperty("results").ValueKind);
        Assert.Equal(JsonValueKind.Null, h.PlayerRound(h.P("Bo")).GetProperty("counts").ValueKind);
        h.Wait(WouldYouRatherGame.Tunables[1].Default + 1);
        Assert.Equal("reveal", h.Phase);
        Assert.Equal(WouldYouRatherGame.CorrectPoints, h.P("Ann").Score);
    }
}

public class OpinionSeedTests
{
    [Theory]
    [InlineData(HotTakeGame.GameId)]
    [InlineData(WouldYouRatherGame.GameId)]
    public void Both_editions_have_plenty_of_fresh_prompts(string gameId)
    {
        var all = SeedContent.For(gameId);
        var party = all.Where(i => i.In("party-night") && !i.In("christmas")).ToList();
        var christmas = all.Where(i => i.In("christmas") && !i.In("party-night")).ToList();
        Assert.True(party.Count >= 60, $"{gameId}: {party.Count} Party Night items");
        Assert.True(christmas.Count >= 30, $"{gameId}: {christmas.Count} Christmas items");
        Assert.Equal(all.Count, all.Select(i => (i.Prompt, i.Answer)).Distinct().Count());
        if (gameId == WouldYouRatherGame.GameId)
            Assert.All(all, i => { Assert.False(string.IsNullOrWhiteSpace(i.Answer), i.Prompt); Assert.NotEqual(i.Prompt, i.Answer); });
        string[] holiday = ["christmas", "santa", "elf", "reindeer", "snowman", "sleigh", "jingle", "carol", "advent", "mistletoe"];
        Assert.All(party, i => Assert.DoesNotContain(holiday, w => System.Text.RegularExpressions.Regex.IsMatch($"{i.Prompt} {i.Answer}", $@"\b{w}", System.Text.RegularExpressions.RegexOptions.IgnoreCase)));
    }
}
