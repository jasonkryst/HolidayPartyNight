using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Games.CharadesRelay;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Games;

public class CharadesRelayTests
{
    private const string Game = CharadesRelayGame.GameId;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static ContentItem Prompt(string text, string? level = null, params string[] also) =>
        new(Guid.NewGuid(), Game, text, null, also, null, level is null ? [] : [level]);

    /// <summary>Distinct words of a kind no fuzzy match confuses.</summary>
    private static readonly string[] Words = ["Elephant", "Violin", "Bowling", "Karate", "Mermaid", "Juggling", "Astronaut", "Scarecrow", "Toothbrush", "Windmill"];

    private static Harness Start(IContentSource? content = null, IGameSettingsSource? settings = null, params string[] names) =>
        new Harness(content ?? new ListContent([.. Words.Select(w => Prompt(w))]), settings: settings)
            .WithPlayers(names.Length > 0 ? names : ["Ann", "Bo", "Cy"]).StartGame(Game);

    private static Player Actor(Harness h) => h.Players.Single(p => p.Id == h.HostRound().GetProperty("actor").GetProperty("id").GetGuid());
    private static List<Player> Guessers(Harness h) => h.Players.Where(p => p != Actor(h)).ToList();
    private static JsonElement ActorView(Harness h) => h.PlayerRound(Actor(h));
    private static string Showing(Harness h) => ActorView(h).GetProperty("prompt").GetString()!;
    private static void Guess(Harness h, Player p, string text) => h.Act(p, "guess", new { text });
    private static void Begin(Harness h) { h.Wait(CharadesRelayGame.ReadySeconds + 0.2); Assert.Equal("act", h.Phase); }

    [Theory]
    [InlineData("easy", 100)]
    [InlineData("medium", 150)]
    [InlineData("hard", 200)]
    [InlineData(null, 150)]
    public void The_first_right_guess_scores_for_both_and_brings_the_next_prompt(string? level, int points)
    {
        var h = Start(new ListContent([.. Words.Select(w => Prompt(w, level))]));
        Begin(h);
        var (actor, winner, late) = (Actor(h), Guessers(h)[0], Guessers(h)[1]);
        var first = Showing(h);
        Guess(h, winner, first.ToLowerInvariant());
        Assert.Equal((points, points, 0), (actor.Score, winner.Score, late.Score));
        Assert.NotEqual(first, Showing(h));
        Assert.Equal("act", h.Phase);

        Guess(h, late, first); // a moment too late: no points, and it isn't called wrong
        Assert.Equal(0, late.Score);
        Assert.Equal("beaten", h.PlayerRound(late).GetProperty("feedback").GetString());
        Assert.Equal(points, actor.Score);
    }

    [Theory]
    [InlineData("elefant", true)]
    [InlineData("an Elephant!", true)]
    [InlineData("jumbo", true)] // another accepted answer
    [InlineData("giraffe", false)]
    [InlineData("", false)]
    [InlineData("    ", false)]
    public void Spelling_is_forgiven_but_not_a_wrong_answer(string guess, bool right)
    {
        var h = Start(new ListContent(Prompt("Elephant", null, "Jumbo")));
        Begin(h);
        var g = Guessers(h)[0];
        Guess(h, g, guess);
        Assert.Equal(right ? 150 : 0, g.Score);
    }

    [Fact]
    public void The_tv_and_the_guessers_never_get_the_prompt_or_the_guesses_while_acting()
    {
        var h = Start();
        Begin(h);
        var g = Guessers(h);
        Guess(h, g[0], "hippopotamus");
        var word = Showing(h);
        string Tv() => JsonSerializer.Serialize(h.Room.HostView(), Web);
        Assert.DoesNotContain(word, Tv());
        Assert.DoesNotContain("hippopotamus", Tv());
        Assert.All(g, p => Assert.DoesNotContain(word, JsonSerializer.Serialize(h.Room.PlayerView(p.Id), Web)));
        Assert.Equal(1, h.HostRound().GetProperty("guesses").GetInt32());

        Guess(h, g[1], word);
        Assert.DoesNotContain(word, Tv());
        h.Wait(CharadesRelayGame.ActSeconds + 0.2);
        Assert.Equal("recap", h.Phase);
        Assert.All(Words, w => Assert.DoesNotContain(w, Tv())); // not even in the recap
        var seen = h.PlayerRound(g[0]).GetProperty("recap").EnumerateArray().ToList();
        Assert.Contains(seen, r => r.GetProperty("prompt").GetString() == word && r.GetProperty("by").GetProperty("id").GetGuid() == g[1].Id);
        Assert.Contains(seen, r => r.GetProperty("by").ValueKind == JsonValueKind.Null); // the one nobody got
    }

    [Fact]
    public void Nobody_sees_a_prompt_before_the_turn_starts()
    {
        var h = Start();
        Assert.Equal("ready", h.Phase);
        Assert.All(h.Players, p => Assert.Equal(JsonValueKind.Null, h.PlayerRound(p).GetProperty("prompt").ValueKind));
        Guess(h, Guessers(h)[0], Words[0]);
        Assert.Equal(0, h.HostRound().GetProperty("guesses").GetInt32());
    }

    [Fact]
    public void Only_the_actor_can_pass_and_a_late_tap_does_not_skip_the_next_prompt()
    {
        var h = Start();
        Begin(h);
        var g = Guessers(h)[0];
        var first = Showing(h);
        int Number() => ActorView(h).GetProperty("number").GetInt32();
        var number = Number();

        h.Act(g, "pass", new { number });
        h.Act(Actor(h), "pass", new { });
        h.Act(Actor(h), "pass", new { number = 99 });
        Assert.Equal(first, Showing(h));

        h.Act(Actor(h), "pass", new { number });
        var second = Showing(h);
        Assert.NotEqual(first, second);
        h.Act(Actor(h), "pass", new { number }); // a double tap
        Assert.Equal(second, Showing(h));
        Assert.All(h.Players, p => Assert.Equal(0, p.Score));
    }

    [Fact]
    public void The_actor_cannot_guess_and_guesses_are_spaced_out_and_cut_to_length()
    {
        var h = Start();
        Begin(h);
        var g = Guessers(h)[0];
        Guess(h, Actor(h), Showing(h));
        Assert.All(h.Players, p => Assert.Equal(0, p.Score));

        Guess(h, g, new string('x', 5000));
        Guess(h, g, Showing(h)); // straight after another guess: ignored
        h.Act(g, "guess", new { text = new[] { "a" } });
        Assert.Equal((1, 0), (h.HostRound().GetProperty("guesses").GetInt32(), g.Score));
        h.Wait(0.7);
        Guess(h, g, Showing(h));
        Assert.Equal(150, g.Score);
    }

    [Fact]
    public void Every_actor_is_a_different_player_and_the_game_ends()
    {
        var h = Start(names: ["Ann", "Bo", "Cy", "Dee", "Eli"]);
        var actors = new List<Guid>();
        while (h.Room.Stage == RoomStage.Playing)
        {
            actors.Add(Actor(h).Id);
            h.Wait(CharadesRelayGame.ReadySeconds + CharadesRelayGame.ActSeconds + CharadesRelayGame.RecapSeconds + 0.4);
            Assert.True(actors.Count <= 4);
        }
        Assert.Equal(4, actors.Distinct().Count());
    }

    [Fact]
    public void Someone_whose_phone_is_gone_is_not_called_up()
    {
        var h = Start(names: ["Ann", "Bo", "Cy", "Dee"]);
        var gone = Guessers(h)[0];
        h.Room.SetConnected(gone.Id, false);
        while (h.Room.Stage == RoomStage.Playing)
        {
            Assert.NotEqual(gone.Id, Actor(h).Id);
            h.Wait(CharadesRelayGame.ReadySeconds + CharadesRelayGame.ActSeconds + CharadesRelayGame.RecapSeconds + 0.4);
        }
    }

    [Fact]
    public void Running_out_of_prompts_ends_the_game_instead_of_showing_a_blank()
    {
        var h = Start(new ListContent(Prompt("Elephant")));
        Begin(h);
        Guess(h, Guessers(h)[0], "elephant");
        Assert.Equal("recap", h.Phase);
        h.Wait(CharadesRelayGame.RecapSeconds + 0.2);
        Assert.Equal(RoomStage.RoundResults, h.Room.Stage);
    }

    [Fact]
    public void The_admins_settings_apply()
    {
        var h = Start(settings: new FixedSettings(Game, new() { ["turns"] = 1, ["seconds"] = 30 }));
        Begin(h);
        h.Wait(30.2);
        Assert.Equal("recap", h.Phase);
        h.Wait(CharadesRelayGame.RecapSeconds + 0.2);
        Assert.Equal(RoomStage.RoundResults, h.Room.Stage);
    }

    [Theory]
    [InlineData("party-night", 60)]
    [InlineData("christmas", 32)]
    public void Ships_enough_different_prompts_at_every_level(string edition, int count)
    {
        var items = SeedContent.For(Game).Where(i => i.In(edition)).ToList();
        Assert.Equal(count, items.Select(i => i.Prompt).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(items, i => { Assert.Single(i.Tags, t => t is "easy" or "medium" or "hard"); Assert.True(i.Prompt.Length <= 40); });
        Assert.All(new[] { "easy", "medium", "hard" }, l => Assert.True(items.Count(i => i.Tags.Contains(l)) >= count / 4));
    }

    [Fact]
    public void Party_night_plays_it_by_default_and_christmas_only_offers_it()
    {
        Assert.Contains(Game, EditionCatalog.Shared.Get("party-night").Games);
        Assert.DoesNotContain(Game, EditionCatalog.Shared.Get("christmas").Games);
        var h = new Harness().WithPlayers("Hal", "Bo", "Cy");
        Assert.Null(h.Room.Configure(h.P("Hal").Id, [Game], null));
    }
}
