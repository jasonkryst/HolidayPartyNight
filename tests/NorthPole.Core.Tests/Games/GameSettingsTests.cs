using NorthPole.Core.Games;
using NorthPole.Core.Games.ReindeerQuiz;
using NorthPole.Core.Games.OddElfOut;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Games;

public class GameSettingsTests
{
    [Fact]
    public void Overrides_ChangeRoundCountAndTimer()
    {
        var settings = new FixedSettings(ReindeerQuizGame.GameId, new() { ["questions"] = 3, ["seconds"] = 10 });
        var h = new Harness(settings: settings).WithPlayers("A", "B").StartGame(ReindeerQuizGame.GameId);
        Assert.Equal(3, h.HostRound().GetProperty("total").GetInt32());
        h.Wait(9.5);
        Assert.Equal("question", h.Phase);
        h.Wait(1);
        Assert.Equal("reveal", h.Phase);
    }

    [Fact]
    public void Overrides_AreClampedToTheDeclaredRange()
    {
        var settings = new FixedSettings(ReindeerQuizGame.GameId, new() { ["questions"] = 999 });
        var h = new Harness(settings: settings).WithPlayers("A", "B").StartGame(ReindeerQuizGame.GameId);
        var max = ReindeerQuizGame.Tunables.Single(s => s.Key == "questions").Max;
        Assert.True(h.HostRound().GetProperty("total").GetInt32() <= max);
    }

    [Theory]
    [InlineData(null, 10)]   // the default
    [InlineData(25, 25)]     // the admin gave this game longer
    [InlineData(1, 5)]       // clamped to the minimum
    [InlineData(500, 60)]    // and the maximum
    public void Rules_screen_lasts_as_long_as_the_admin_set(int? setting, int seconds)
    {
        var values = setting is null ? new Dictionary<string, int>() : new() { [GameCatalog.IntroSetting.Key] = setting.Value };
        var h = new Harness(settings: new FixedSettings(ReindeerQuizGame.GameId, values)).WithPlayers("A", "B");
        Assert.Null(h.Room.Configure(h.P("A").Id, [ReindeerQuizGame.GameId], null));
        Assert.Null(h.Room.StartGame(h.P("A").Id));
        Assert.Equal(NorthPole.Core.Rooms.RoomStage.RoundIntro, h.Room.Stage);
        var tv = System.Text.Json.JsonSerializer.SerializeToElement(h.Room.HostView(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal(seconds, tv.GetProperty("introSeconds").GetDouble());
        h.Wait(seconds - 0.5);
        Assert.Equal(NorthPole.Core.Rooms.RoomStage.RoundIntro, h.Room.Stage);
        h.Wait(1);
        Assert.Equal(NorthPole.Core.Rooms.RoomStage.Playing, h.Room.Stage);
    }

    [Fact]
    public void Every_game_has_the_rules_time_setting() =>
        Assert.All(GameCatalog.CreateDefault().All, g => Assert.Contains(GameCatalog.CreateDefault().Settings(g.Id), s => s.Key == GameCatalog.IntroSetting.Key));

    [Fact]
    public void NoOverrides_UseDefaults()
    {
        var h = new Harness().WithPlayers("A", "B").StartGame(ReindeerQuizGame.GameId);
        Assert.Equal(ReindeerQuizGame.QuestionCount, h.HostRound().GetProperty("total").GetInt32());
    }

    [Fact]
    public void EveryDeclaredSetting_HasADefaultInsideItsRange()
    {
        var catalog = GameCatalog.CreateDefault();
        foreach (var g in catalog.All)
            foreach (var s in catalog.Settings(g.Id))
            {
                Assert.InRange(s.Default, s.Min, s.Max);
                Assert.Single(catalog.Settings(g.Id), x => x.Key == s.Key);
            }
        Assert.NotEmpty(catalog.Settings(OddElfOutGame.GameId));
    }
}
