using NorthPole.Core.Games.CountdownFreeze;
using NorthPole.Core.Tests.Support;
using System.Text.Json;

namespace NorthPole.Core.Tests.Games;

public class CountdownFreezeTests
{
    private const string Game = CountdownFreezeGame.GameId;

    private static Harness Start(params string[] names) => new Harness().WithPlayers(names).StartGame(Game);
    private static long Ms(Harness h, double secondsAgo = 0) => h.Clock.Now.AddSeconds(-secondsAgo).ToUnixTimeMilliseconds();
    private static JsonElement[] Results(Harness h) => h.HostRound().GetProperty("results").EnumerateArray().ToArray();
    private static double Seconds(JsonElement r) => r.GetProperty("stop").GetProperty("seconds").GetDouble();

    [Theory]
    [InlineData(10, 600)]
    [InlineData(10.1, 600)]
    [InlineData(9.9, 600)]
    [InlineData(10.2, 420)]
    [InlineData(9.0, 290)]
    [InlineData(11.0, 290)]
    [InlineData(14, 0)]
    [InlineData(29, 0)]
    [InlineData(1, 0)]
    public void Closer_to_ten_scores_more(double seconds, int points) => Assert.Equal(points, CountdownFreezeGame.PointsFor(seconds));

    [Fact]
    public void Players_start_and_stop_on_their_own_and_the_closest_is_first()
    {
        var h = Start("Ann", "Bo");
        h.Act(h.P("Ann"), "start", new { at = Ms(h) });
        h.Wait(3);
        h.Act(h.P("Bo"), "start", new { at = Ms(h) });
        h.Wait(8);
        h.Act(h.P("Ann"), "stop", new { at = Ms(h) });  // 11.0
        Assert.Equal("count", h.Phase);
        h.Wait(2);
        h.Act(h.P("Bo"), "stop", new { at = Ms(h) });   // 10.0
        h.Wait(1.5);
        Assert.Equal("result", h.Phase); // both stopped: no waiting for the full 30 seconds
        Assert.Equal(["Bo", "Ann"], Results(h).Select(r => r.GetProperty("player").GetProperty("name").GetString()));
        Assert.Equal((600, 290), (h.P("Bo").Score, h.P("Ann").Score));
    }

    [Fact]
    public void Slow_wifi_doesnt_change_the_count_but_made_up_times_are_limited()
    {
        var h = Start("Lag", "Liar", "Cy");
        h.Wait(2);
        h.Act(h.P("Lag"), "start", new { at = Ms(h, 1) });       // tapped a second before it arrived
        h.Act(h.P("Liar"), "start", new { at = 0 });              // "I started in 1970"
        h.Wait(9.5);
        h.Act(h.P("Lag"), "stop", new { at = Ms(h, 0.5) });      // 10.0 between the taps
        h.Act(h.P("Liar"), "stop", new { at = Ms(h, -3600) });    // "I stop in an hour"
        h.Wait(25);
        var by = Results(h).ToDictionary(r => r.GetProperty("player").GetProperty("name").GetString()!, Seconds);
        Assert.Equal(10, by["Lag"], 2);
        Assert.Equal(11, by["Liar"], 1); // at most 1.5 s earlier than it arrived, never later than now
    }

    [Fact]
    public void Nobody_can_see_a_clock_or_anyones_time_before_the_reveal()
    {
        var h = Start("Ann", "Bo");
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        h.Act(h.P("Ann"), "start", new { at = Ms(h) });
        h.Wait(10);
        h.Act(h.P("Ann"), "stop", new { at = Ms(h) });
        foreach (var view in new[] { h.Room.HostView(), h.Room.PlayerView(h.P("Ann").Id), h.Room.PlayerView(h.P("Bo").Id) })
            Assert.Equal(0, JsonSerializer.SerializeToElement(view, web).GetProperty("phaseEndsAt").GetInt64());
        Assert.Equal(JsonValueKind.Null, h.HostRound().GetProperty("results").ValueKind);
        var mine = h.PlayerRound(h.P("Ann"));
        Assert.True(mine.GetProperty("stopped").GetBoolean());
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("mine").ValueKind);
        Assert.Equal(0, h.P("Ann").Score); // the score doesn't give it away either
    }

    [Fact]
    public void Out_of_order_repeated_and_malformed_taps_are_ignored()
    {
        var h = Start("Ann", "Bo");
        var ann = h.P("Ann");
        h.Act(ann, "stop", new { at = Ms(h) });                 // not started
        Assert.False(h.PlayerRound(ann).GetProperty("stopped").GetBoolean());
        h.Act(ann, "start", new { at = "soon" });               // no usable time: when it arrived
        h.Wait(0.3);
        h.Act(ann, "stop", new { at = Ms(h) });                 // a double tap on START
        h.Act(ann, "start", new { at = Ms(h) });                // can't restart the count
        Assert.False(h.PlayerRound(ann).GetProperty("stopped").GetBoolean());
        h.Wait(9.7);
        h.Act(ann, "stop", new { at = double.MaxValue });
        h.Act(ann, "stop", new { at = Ms(h, 1) });              // only the first stop counts
        h.Act(ann, "dance", new { });
        h.Wait(25);
        Assert.Equal(10, Seconds(Assert.Single(Results(h))), 1);
    }

    [Fact]
    public void Someone_who_never_stops_scores_nothing_and_the_game_moves_on()
    {
        var h = Start("Ann", "Bo");
        h.Act(h.P("Ann"), "start", new { at = Ms(h) });
        h.Wait(CountdownFreezeGame.CountSeconds + 0.5);
        Assert.Equal("result", h.Phase);
        Assert.Empty(Results(h));
        h.Act(h.P("Ann"), "stop", new { at = Ms(h) });
        Assert.Empty(Results(h));
        h.Wait(3 * (CountdownFreezeGame.CountSeconds + CountdownFreezeGame.ResultSeconds));
        Assert.NotEqual(NorthPole.Core.Rooms.RoomStage.Playing, h.Room.Stage);
        Assert.All(h.Players, p => Assert.Equal(0, p.Score));
    }
}
