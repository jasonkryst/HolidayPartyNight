using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Games.KnowTheGuest;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Games;

public class KnowTheGuestTests
{
    private const string Game = KnowTheGuestGame.GameId;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A round with Bo as the guest.</summary>
    private static Harness Start(params string[] names)
    {
        var h = new Harness().WithPlayers(names);
        Assert.Null(h.Room.SetGuest(h.Players[0].Id, h.P("Bo").Id));
        return h.StartGame(Game);
    }

    private static void Say(Harness h, string who, string text) => h.Act(h.P(who), "answer", new { text });

    [Theory]
    [InlineData("Lasagne", "lasagna", true)]
    [InlineData("My mum's lasagne", "lasagne", true)]
    [InlineData("Pizza", "pepperoni pizza", true)]
    [InlineData("the beach", "Beach!", true)]
    [InlineData("😂", "😂", true)]
    [InlineData("😂", "❤️", false)]
    [InlineData("Tea", "Coffee", false)]
    [InlineData("1994", "1995", false)]
    [InlineData("Red", "Bed", false)]
    public void Forgives_spelling_but_not_wrong_answers(string truth, string guess, bool match) =>
        Assert.Equal(match, KnowTheGuestGame.Matches(truth, guess));

    [Fact]
    public void Matches_score_and_the_guest_earns_their_share()
    {
        var h = Start("Hal", "Bo", "Cy", "Dee");
        Say(h, "Bo", "Pizza");
        Say(h, "Hal", "piza");
        Say(h, "Cy", "Sushi");
        Assert.Equal("answer", h.Phase);
        Say(h, "Dee", "pizza");
        Assert.Equal("reveal", h.Phase); // everyone's in: no waiting
        Assert.Equal((200, 0, 200), (h.P("Hal").Score, h.P("Cy").Score, h.P("Dee").Score));
        Assert.Equal(130, h.P("Bo").Score); // two of three friends
        Assert.Equal("Pizza", h.HostRound().GetProperty("truth").GetString());
        Assert.True(h.PlayerRound(h.P("Hal")).GetProperty("right").GetBoolean());
        Assert.False(h.PlayerRound(h.P("Cy")).GetProperty("right").GetBoolean());
        Assert.Equal(130, h.PlayerRound(h.P("Bo")).GetProperty("points").GetInt32());
    }

    [Fact]
    public void Nothing_anyone_typed_is_visible_before_the_reveal()
    {
        var h = Start("Hal", "Bo", "Cy");
        Say(h, "Bo", "Secret-answer");
        Say(h, "Hal", "Hidden-guess");
        var tv = JsonSerializer.Serialize(h.Room.HostView(), Web);
        var cy = JsonSerializer.Serialize(h.Room.PlayerView(h.P("Cy").Id), Web);
        var hal = JsonSerializer.Serialize(h.Room.PlayerView(h.P("Hal").Id), Web);
        var bo = JsonSerializer.Serialize(h.Room.PlayerView(h.P("Bo").Id), Web);
        Assert.All([tv, cy, hal], v => Assert.DoesNotContain("Secret-answer", v));
        Assert.All([tv, cy, bo], v => Assert.DoesNotContain("Hidden-guess", v));
        Assert.Contains("Secret-answer", bo); // their own answer, on their own phone
        Assert.Equal(0, h.P("Hal").Score);
    }

    [Fact]
    public void Answers_are_clamped_and_junk_is_ignored()
    {
        var h = Start("Hal", "Bo");
        h.Act(h.P("Hal"), "answer", new { });
        h.Act(h.P("Hal"), "answer", new { text = "   " });
        h.Act(h.P("Hal"), "answer", new { text = new[] { "a" } });
        h.Act(h.P("Hal"), "guess", new { text = "pizza" });
        Assert.Empty(h.HostRound().GetProperty("answered").EnumerateArray());
        Say(h, "Hal", new string('x', 5000));
        Assert.Equal(KnowTheGuestGame.MaxLength, h.PlayerRound(h.P("Hal")).GetProperty("myAnswer").GetString()!.Length);
        Say(h, "Hal", "Pizza"); // changed their mind in time
        Say(h, "Bo", "Pizza");
        Say(h, "Hal", "Too late");
        Assert.Equal(200, h.P("Hal").Score);
    }

    [Fact]
    public void A_guest_who_says_nothing_scores_nobody_and_the_game_still_ends()
    {
        var h = Start("Hal", "Bo");
        Say(h, "Hal", "Pizza");
        h.Wait(KnowTheGuestGame.AnswerSeconds + 0.5);
        Assert.Equal("reveal", h.Phase);
        Assert.Equal(JsonValueKind.Null, h.HostRound().GetProperty("truth").ValueKind);
        h.Wait(9 * (KnowTheGuestGame.AnswerSeconds + KnowTheGuestGame.RevealSeconds));
        Assert.NotEqual(RoomStage.Playing, h.Room.Stage);
        Assert.All(h.Players, p => Assert.Equal(0, p.Score));
    }

    [Theory]
    [InlineData(true)]  // the crown was taken away
    [InlineData(false)] // the guest's phone is gone
    public void Someone_here_steps_in_when_the_guest_is_gone(bool cleared)
    {
        var h = new Harness().WithPlayers("Hal", "Bo", "Cy");
        var hal = h.P("Hal").Id;
        h.Room.SetGuest(hal, h.P("Bo").Id);
        Assert.Null(h.Room.Configure(hal, [Game], null));
        Assert.Null(h.Room.StartGame(hal)); // the rules are on screen
        if (cleared) h.Room.SetGuest(hal, null);
        h.Room.SetConnected(h.P("Bo").Id, false);
        h.Room.Advance(hal);
        Assert.Equal(RoomStage.Playing, h.Room.Stage);
        Assert.Contains(h.HostRound().GetProperty("guest").GetProperty("name").GetString(), new[] { "Hal", "Cy" });
    }

    [Fact]
    public void Offered_only_while_there_is_a_guest()
    {
        var room = new Room("TEST", GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent(), edition: EditionCatalog.Shared.Get("party-night"));
        var (hal, bo) = (room.Join("Hal", null).Player!.Id, room.Join("Bo", null).Player!.Id);
        bool Listed() => JsonSerializer.SerializeToElement(room.PlayerView(hal), Web).GetProperty("catalog").EnumerateArray().Any(g => g.GetProperty("id").GetString() == Game);

        Assert.False(Listed());
        Assert.DoesNotContain(Game, room.Playlist);
        Assert.NotNull(room.Configure(hal, [Game], null)); // a hand-made request can't add it either

        room.SetGuest(hal, bo);
        Assert.True(Listed());
        Assert.Contains(Game, room.Playlist); // an untouched line-up gains it

        room.Configure(hal, [Game, "hot-take"], null);
        room.SetGuest(hal, null);
        Assert.False(Listed());
        Assert.Equal(["hot-take"], room.Playlist); // the host's own line-up just loses it

        room.SetGuest(hal, bo);
        Assert.Equal(["hot-take"], room.Playlist);
        room.Configure(hal, [Game], null);
        Assert.True(room.Kick(hal, bo));
        Assert.NotEmpty(room.Playlist);
        Assert.DoesNotContain(Game, room.Playlist);
    }

    [Fact]
    public void Christmas_leaves_it_out_but_can_add_it_for_a_guest()
    {
        var h = new Harness().WithPlayers("Hal", "Bo");
        h.Room.SetGuest(h.P("Hal").Id, h.P("Bo").Id);
        Assert.DoesNotContain(Game, h.Room.Playlist);
        Assert.Null(h.Room.Configure(h.P("Hal").Id, [Game], null));
        Assert.Equal([Game], h.Room.Playlist);
    }

    [Fact]
    public void Ships_thirty_different_questions()
    {
        var items = SeedContent.For(Game);
        Assert.Equal(30, items.Select(i => i.Prompt).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(items, i => { Assert.True(i.In("party-night")); Assert.True(i.Prompt.Length <= 60); });
    }
}
