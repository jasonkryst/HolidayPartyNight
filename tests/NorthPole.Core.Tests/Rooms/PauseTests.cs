using System.Text.Json;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>The pause screen, and a Watch Party's halftime predictions.</summary>
public class PauseTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly FakeClock _clock = new();
    private readonly RecordingObserver _observer = new();
    private readonly Room _room;
    private readonly Player _hal, _bo, _cy;

    public PauseTests()
    {
        _room = new Room("TEST", GameCatalog.CreateDefault(), _clock, new EmptyContent(), _observer, new Random(3), edition: EditionCatalog.Shared.Get("party-night"));
        _hal = _room.Join("Hal", null).Player!;
        _bo = _room.Join("Bo", null).Player!;
        _cy = _room.Join("Cy", null).Player!;
        Assert.Null(_room.ChooseOccasion(_hal.Id, "watch-party"));
    }

    private static JsonElement Json(object? v) => JsonSerializer.SerializeToElement(v, Web);
    private JsonElement Tv => Json(_room.HostView());
    private JsonElement Phone(Player p) => Json(_room.PlayerView(p.Id));
    private void Wait(double s) { for (var i = 0; i < s * 10; i++) { _clock.Advance(0.1); _room.Tick(); } }
    private double TimeLeft => (_room.CurrentModule!.PhaseEndsAt!.Value.ToUnixTimeMilliseconds() - Tv.GetProperty("serverNow").GetInt64()) / 1000.0;

    private void Play(params string[] games)
    {
        Assert.Null(_room.Configure(_hal.Id, games, null, surprises: false));
        Assert.Null(_room.StartGame(_hal.Id));
        Assert.Null(_room.Advance(_hal.Id));
        Assert.Equal(RoomStage.Playing, _room.Stage);
    }

    /// <summary>Paused at halftime, with these predictions made.</summary>
    private void Halftime(params (Player Who, int First, int Second)[] picks)
    {
        Assert.Null(_room.SetPaused(_hal.Id, true));
        Assert.Null(_room.OpenPredictions(_hal.Id, "Reds", "Blues"));
        foreach (var (who, a, b) in picks) Assert.Null(_room.Predict(who.Id, a, b));
    }

    private Room Restart()
    {
        var state = JsonSerializer.Deserialize<RoomState>(JsonSerializer.Serialize(_room.ExportState(), Web), Web)!;
        var back = Room.Restore(state, GameCatalog.CreateDefault(), _clock, new EmptyContent());
        foreach (var p in state.Players) back.Join(p.Name, null, p.Token);
        return back;
    }

    // ---------------------------------------------------------------- pause

    [Fact]
    public void A_game_resumes_with_the_same_time_left()
    {
        Play("hot-take");
        Wait(5);
        var left = TimeLeft;
        Assert.Null(_room.SetPaused(_hal.Id, true));
        Wait(45 * 60);
        Assert.Equal(RoomStage.Playing, _room.Stage);
        Assert.Equal(left, TimeLeft, 1);
        _room.PlayerAction(_bo.Id, "take", Json(new { rating = 5, prediction = 5 }));
        Assert.Empty(Tv.GetProperty("round").GetProperty("answered").EnumerateArray()); // nothing counts while paused

        Assert.Null(_room.SetPaused(_hal.Id, false));
        Assert.Equal(left, TimeLeft, 1);
        _room.PlayerAction(_bo.Id, "take", Json(new { rating = 5, prediction = 5 }));
        Assert.Single(Tv.GetProperty("round").GetProperty("answered").EnumerateArray());
        var phase = _room.CurrentModule!.Phase;
        Wait(left + 0.3);
        Assert.NotEqual(phase, _room.CurrentModule!.Phase);
    }

    [Fact]
    public void The_rules_and_scores_screens_wait_too_and_a_second_pause_works()
    {
        Assert.Null(_room.Configure(_hal.Id, ["hot-take", "cookie-jar"], null));
        Assert.Null(_room.StartGame(_hal.Id));
        for (var i = 0; i < 2; i++)
        {
            Assert.Null(_room.SetPaused(_hal.Id, true));
            Assert.Null(_room.SetPaused(_hal.Id, true)); // a double tap is harmless
            Wait(60);
            Assert.Equal(RoomStage.RoundIntro, _room.Stage);
            Assert.Null(_room.SetPaused(_hal.Id, false));
            Wait(3);
            Assert.Equal(RoomStage.RoundIntro, _room.Stage);
        }
        Wait(5);
        Assert.Equal(RoomStage.Playing, _room.Stage);
    }

    [Fact]
    public void Only_the_host_can_pause_and_only_a_party_under_way()
    {
        Assert.NotNull(_room.SetPaused(_hal.Id, true)); // still in the lobby
        Play("hot-take");
        Assert.NotNull(_room.SetPaused(_bo.Id, true));
        Assert.NotNull(_room.SetPaused(Guid.NewGuid(), true));
        Assert.False(_room.Paused);
        Assert.Null(_room.SetPaused(_hal.Id, true));
        Assert.NotNull(_room.SetPaused(_bo.Id, false));
        Assert.NotNull(_room.Advance(_hal.Id));
        var before = _room.CurrentModule!.Phase;
        _room.HostAdvance(); // Enter on the TV
        Assert.Equal((true, before), (_room.Paused, _room.CurrentModule!.Phase));

        // The host's phone dies during the match: the next host can carry on.
        _room.SetConnected(_hal.Id, false);
        Assert.Null(_room.SetPaused(_bo.Id, false));
        Assert.False(_room.Paused);
    }

    [Fact]
    public void Notes_and_the_idle_check_keep_real_time_during_a_pause()
    {
        Play("hot-take");
        Assert.Null(_room.SendNote(_bo.Id, null, "Goal!", false));
        Assert.Null(_room.SetPaused(_hal.Id, true));
        Assert.NotNull(_room.SendNote(_bo.Id, null, "Another!", false));
        Wait(Room.NoteCooldown.TotalSeconds + 0.1);
        Assert.Equal(0, Phone(_bo).GetProperty("noteCooldownUntil").GetInt64());
        Assert.Null(_room.SendNote(_bo.Id, null, "Another!", false));
        Assert.Equal(_clock.Now, _room.LastActivity);

        Assert.Null(_room.SetPaused(_hal.Id, false));
        var phone = Phone(_bo);
        Assert.Equal(8000, phone.GetProperty("noteCooldownUntil").GetInt64() - phone.GetProperty("serverNow").GetInt64());
    }

    [Fact]
    public void The_pause_screen_speaks_the_occasions_or_the_editions_words()
    {
        Assert.Equal(JsonValueKind.Null, Tv.GetProperty("paused").ValueKind);
        Play("hot-take");
        _room.SetPaused(_hal.Id, true);
        Assert.Equal("The big game is on!", Tv.GetProperty("paused").GetProperty("title").GetString());
        Assert.Equal("The big game is on!", Phone(_bo).GetProperty("paused").GetProperty("title").GetString());

        var h = new Harness().WithPlayers("Ann", "Bo").StartGame("cookie-jar"); // Christmas, no occasion
        Assert.Null(h.Room.SetPaused(h.P("Ann").Id, true));
        Assert.Equal("Cocoa break!", Json(h.Room.HostView()).GetProperty("paused").GetProperty("title").GetString());
        Assert.False(Json(h.Room.PlayerView(h.P("Ann").Id)).GetProperty("canPredict").GetBoolean());
    }

    [Fact]
    public void A_pause_survives_a_restart_and_ending_the_party_lifts_it()
    {
        Play("hot-take");
        _room.SetPaused(_hal.Id, true);
        var back = Restart();
        Assert.True(back.Paused);
        for (var i = 0; i < 600; i++) { _clock.Advance(1); back.Tick(); }
        Assert.Equal(RoomStage.RoundIntro, back.Stage); // an interrupted game starts over
        Assert.Null(back.SetPaused(_hal.Id, false));
        for (var i = 0; i < 60; i++) { _clock.Advance(1); back.Tick(); }
        Assert.Equal(RoomStage.Playing, back.Stage);

        Assert.Null(_room.EndGame(_hal.Id));
        Assert.Equal((RoomStage.Finished, false), (_room.Stage, _room.Paused));
        Assert.Null(_room.PlayAgain(_hal.Id));
        Assert.False(_room.Paused);
    }

    // ---------------------------------------------------------------- halftime predictions

    [Theory]
    [InlineData(24, 17, 700)] // exact: winner, total and bonus
    [InlineData(21, 20, 400)] // right winner and the right total
    [InlineData(17, 24, 200)] // the right total, but the wrong winner
    [InlineData(50, 3, 200)]  // the winner only
    [InlineData(0, 60, 0)]
    public void Points_for_a_prediction(int first, int second, int points)
    {
        Play("hot-take", "cookie-jar");
        Halftime((_bo, first, second), (_cy, 24, 17));
        Assert.Null(_room.SettlePredictions(_hal.Id, 24, 17));
        Assert.Equal((points, 700, 0), (_bo.Score, _cy.Score, _hal.Score));
        Assert.NotNull(_room.SettlePredictions(_hal.Id, 24, 17)); // only once
        Assert.Equal(700, _cy.Score);
    }

    [Fact]
    public void A_draw_is_a_result_too()
    {
        Play("hot-take", "cookie-jar");
        Halftime((_bo, 1, 1), (_cy, 2, 1));
        Assert.Null(_room.SettlePredictions(_hal.Id, 2, 2));
        Assert.Equal((200, 200), (_bo.Score, _cy.Score)); // Bo called the draw; Cy's total was closest
    }

    [Fact]
    public void Predictions_need_the_host_a_pause_a_watch_party_and_two_teams()
    {
        Play("hot-take");
        Assert.NotNull(_room.OpenPredictions(_hal.Id, "Reds", "Blues")); // not paused
        _room.SetPaused(_hal.Id, true);
        Assert.True(Phone(_hal).GetProperty("canPredict").GetBoolean());
        Assert.False(Phone(_bo).GetProperty("canPredict").GetBoolean());
        Assert.NotNull(_room.OpenPredictions(_bo.Id, "Reds", "Blues"));
        Assert.NotNull(_room.OpenPredictions(_hal.Id, "Reds", "  "));
        Assert.NotNull(_room.OpenPredictions(_hal.Id, "Reds", "reds"));
        Assert.NotNull(_room.Predict(_bo.Id, 1, 0));
        Assert.Null(_room.OpenPredictions(_hal.Id, new string('R', 500), "Blues"));
        Assert.Equal(Room.MaxTeamName, Tv.GetProperty("predictions").GetProperty("first").GetString()!.Length);
        Assert.NotNull(_room.OpenPredictions(_hal.Id, "Greens", "Golds")); // already started

        var h = new Harness().WithPlayers("Ann", "Bo").StartGame("cookie-jar");
        h.Room.SetPaused(h.P("Ann").Id, true);
        Assert.NotNull(h.Room.OpenPredictions(h.P("Ann").Id, "Reds", "Blues")); // Christmas has no Watch Party
    }

    [Fact]
    public void Picks_are_checked_secret_until_locked_and_final_after_that()
    {
        Play("hot-take", "cookie-jar");
        Halftime();
        Assert.NotNull(_room.Predict(_bo.Id, -1, 3));
        Assert.NotNull(_room.Predict(_bo.Id, 3, 1000));
        Assert.NotNull(_room.Predict(Guid.NewGuid(), 1, 1));
        Assert.Null(_room.Predict(_bo.Id, 3, 1));
        Assert.Null(_room.Predict(_bo.Id, 31, 14)); // changed their mind
        Assert.Equal(JsonValueKind.Null, Tv.GetProperty("predictions").GetProperty("picks").ValueKind);
        Assert.Equal(JsonValueKind.Null, Phone(_cy).GetProperty("predictions").GetProperty("picks").ValueKind);
        Assert.Equal(1, Tv.GetProperty("predictions").GetProperty("count").GetInt32());
        Assert.Equal([31, 14], Phone(_bo).GetProperty("predictions").GetProperty("mine").EnumerateArray().Select(x => x.GetInt32()));

        Assert.NotNull(_room.ClosePredictions(_bo.Id));
        Assert.Null(_room.SetPaused(_hal.Id, false)); // carrying on locks them
        Assert.NotNull(_room.Predict(_cy.Id, 1, 0));
        Assert.NotNull(_room.Predict(_bo.Id, 1, 0));
        Assert.Equal(1, Tv.GetProperty("predictions").GetProperty("picks").GetArrayLength());
        Assert.NotNull(_room.SettlePredictions(_bo.Id, 1, 0)); // only the host calls the result
        Assert.NotNull(_room.SettlePredictions(_hal.Id, -1, 0));
        Assert.Equal(0, _bo.Score);
    }

    [Fact]
    public void Predictions_nobody_made_do_not_hold_up_the_party()
    {
        Play("hot-take", "cookie-jar");
        Halftime();
        Assert.Null(_room.SetPaused(_hal.Id, false));
        Assert.Equal(JsonValueKind.Null, Tv.GetProperty("predictions").ValueKind);
        Assert.NotNull(_room.SettlePredictions(_hal.Id, 1, 0));
        Assert.Null(_room.EndGame(_hal.Id));
        Assert.Equal(RoomStage.Finished, _room.Stage);
    }

    [Fact]
    public void Points_that_arrive_mid_game_are_not_doubled_or_lost_in_a_restart()
    {
        Play("hot-take", "cookie-jar");
        Halftime((_bo, 24, 17));
        Assert.Null(_room.SetPaused(_hal.Id, false));
        while (_room.RoundIndex == 0) Wait(1);
        Assert.Null(_room.Advance(_hal.Id));
        Assert.Equal((RoomStage.Playing, 1), (_room.Stage, _room.RoundIndex)); // the double-points finale
        var (bo, played) = (_bo.Score, _observer.Awards.Count(a => a.Reason == "prediction"));
        Assert.Equal(0, played);
        Assert.Null(_room.SettlePredictions(_hal.Id, 24, 17));
        Assert.Equal(bo + 700, _bo.Score);
        Assert.Contains(("Bo", 700, "prediction"), _observer.Awards);

        var back = Restart();
        Assert.Equal(bo + 700, back.FindPlayer(_bo.Id)!.Score);
        Assert.NotNull(back.SettlePredictions(_hal.Id, 24, 17)); // still settled
    }

    /// <summary>Plays a one-game party to its end with a prediction outstanding.</summary>
    private void ReachTheEnd()
    {
        Play("cookie-jar");
        Halftime((_bo, 2, 1));
        Assert.Null(_room.SetPaused(_hal.Id, false));
        for (var i = 0; i < 100 && !Tv.GetProperty("predictions").GetProperty("waiting").GetBoolean(); i++) Wait(5);
        Assert.Equal(RoomStage.RoundResults, _room.Stage);
    }

    [Fact]
    public void The_podium_waits_for_the_final_whistle()
    {
        ReachTheEnd();
        Wait(3 * 60);
        Assert.Equal((RoomStage.RoundResults, 0), (_room.Stage, _observer.GamesEnded));
        Assert.NotNull(_room.Advance(_hal.Id));
        _room.HostAdvance();
        Assert.True(Tv.GetProperty("predictions").GetProperty("waiting").GetBoolean());

        var score = _bo.Score;
        Assert.Null(_room.SettlePredictions(_hal.Id, 2, 1));
        Assert.Equal(score + 700, _bo.Score);
        Assert.Equal(RoomStage.RoundResults, _room.Stage); // a moment to read the result
        Wait(Room.ResultsDuration.TotalSeconds + 0.2);
        Assert.Equal((RoomStage.Finished, 1), (_room.Stage, _observer.GamesEnded));
        Assert.Null(_room.PlayAgain(_hal.Id));
        Assert.Equal(JsonValueKind.Null, Tv.GetProperty("predictions").ValueKind);
    }

    [Fact]
    public void The_host_can_call_it_off_and_the_party_finishes()
    {
        ReachTheEnd();
        var score = _bo.Score;
        Assert.NotNull(_room.CancelPredictions(_bo.Id));
        Assert.Null(_room.CancelPredictions(_hal.Id));
        Assert.NotNull(_room.CancelPredictions(_hal.Id));
        Wait(Room.ResultsDuration.TotalSeconds + 0.2);
        Assert.Equal((RoomStage.Finished, score), (_room.Stage, _bo.Score));
    }

    [Fact]
    public void Ending_early_waits_once_and_ending_again_does_not()
    {
        Play("hot-take", "cookie-jar", "shelf-shuffle");
        Halftime((_bo, 2, 1));
        Assert.Null(_room.EndGame(_hal.Id));
        Assert.Equal(RoomStage.RoundResults, _room.Stage);
        Assert.Equal(JsonValueKind.Null, Phone(_bo).GetProperty("surprises").GetProperty("bet").ValueKind); // there's no next game to bet on
        Assert.Null(_room.EndGame(_hal.Id));
        Assert.Equal((RoomStage.Finished, 1), (_room.Stage, _observer.GamesEnded));
    }

    [Fact]
    public void Settling_after_ending_early_goes_to_the_podium_not_the_next_game()
    {
        Play("hot-take", "cookie-jar", "shelf-shuffle");
        Halftime((_bo, 2, 1));
        Assert.Null(_room.EndGame(_hal.Id));
        Assert.Null(_room.SettlePredictions(_hal.Id, 0, 0));
        Wait(Room.ResultsDuration.TotalSeconds + 0.2);
        Assert.Equal(RoomStage.Finished, _room.Stage);
    }

    [Fact]
    public void The_wait_for_the_whistle_survives_a_restart()
    {
        ReachTheEnd();
        var back = Restart();
        for (var i = 0; i < 300; i++) { _clock.Advance(1); back.Tick(); }
        Assert.Equal(RoomStage.RoundResults, back.Stage);
        var score = back.FindPlayer(_bo.Id)!.Score;
        Assert.Null(back.SettlePredictions(_hal.Id, 2, 1));
        Assert.Equal(score + 700, back.FindPlayer(_bo.Id)!.Score);
        for (var i = 0; i < 60; i++) { _clock.Advance(1); back.Tick(); }
        Assert.Equal(RoomStage.Finished, back.Stage);
    }
}
