using System.Text.Json;
using System.Text.RegularExpressions;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>Occasions (Birthday, Snow Day…) tilt a Party Night party; Game Night is Party Night as it always was.</summary>
public class OccasionTests
{
    private static Edition Party => EditionCatalog.Shared.Get("party-night");
    /// <summary>What a new party starts with: everything but the games that need a guest of honor or family facts.</summary>
    private static IEnumerable<string> LineUp => Party.Games.Where(g => g is not ("know-the-guest" or "family-tree"));
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static Room NewRoom(IContentSource? content = null, string edition = "party-night", IGameSettingsSource? settings = null, FakeClock? clock = null, int players = 3)
    {
        var room = new Room("TEST", GameCatalog.CreateDefault(), clock ?? new FakeClock(), content ?? new EmptyContent(), random: new Random(7), settings: settings, edition: EditionCatalog.Shared.Get(edition));
        for (var i = 0; i < players; i++) room.Join($"P{i}", null);
        return room;
    }

    private static Guid Captain(Room room) => room.Players.OrderBy(p => p.JoinOrder).First().Id;
    private static JsonElement View(Room room) => JsonSerializer.SerializeToElement(room.PlayerView(Captain(room)), Web);

    /// <summary>Plays one game's start and returns the items it drew.</summary>
    private static List<ContentItem> Drawn(Room room, string game)
    {
        room.SetGuest(Captain(room), Captain(room)); // for the game that needs one
        Assert.Null(room.Configure(Captain(room), [game], null));
        Assert.Null(room.StartGame(Captain(room)));
        Assert.Null(room.Advance(Captain(room)));
        var used = room.ExportState().UsedContent.ToHashSet();
        return SeedContent.Packs.SelectMany(p => p.Items).Where(i => used.Contains(i.Id)).ToList();
    }

    [Fact]
    public void Party_night_offers_all_five_and_starts_as_game_night()
    {
        var room = NewRoom();
        Assert.Equal("game-night", room.Occasion?.Id);
        Assert.Equal(LineUp, room.ExportState().Playlist);

        var choice = View(room).GetProperty("occasionChoice");
        Assert.Equal("game-night", choice.GetProperty("current").GetString());
        var options = choice.GetProperty("options").EnumerateArray().ToList();
        Assert.Equal(["game-night", "birthday", "reunion", "watch-party", "snow-day"], options.Select(o => o.GetProperty("id").GetString()));
        Assert.All(options, o => Assert.Equal(JsonValueKind.Null, o.GetProperty("problem").ValueKind)); // every one has enough questions
    }

    [Fact]
    public void Editions_without_occasions_have_no_picker()
    {
        var room = NewRoom(edition: "christmas");
        Assert.Null(room.Occasion);
        Assert.Equal(JsonValueKind.Null, View(room).GetProperty("occasionChoice").ValueKind);
        Assert.NotNull(room.ChooseOccasion(Captain(room), "birthday"));
        Assert.Null(room.Occasion);
    }

    [Fact]
    public void Only_the_captain_can_choose_and_only_in_the_lobby()
    {
        var room = NewRoom();
        var guest = room.Players.Single(p => p.Name == "P1").Id;
        Assert.NotNull(room.ChooseOccasion(guest, "birthday"));
        Assert.NotNull(room.ChooseOccasion(Guid.NewGuid(), "birthday"));
        Assert.NotNull(room.ChooseOccasion(Captain(room), "wedding"));
        Assert.NotNull(room.ChooseOccasion(Captain(room), null));
        Assert.Equal("game-night", room.Occasion?.Id);
        Assert.Equal(JsonValueKind.Null, JsonSerializer.SerializeToElement(room.PlayerView(guest), Web).GetProperty("occasionChoice").ValueKind);

        Assert.Null(room.ChooseOccasion(Captain(room), "birthday"));
        Assert.Null(room.StartGame(Captain(room)));
        Assert.NotNull(room.ChooseOccasion(Captain(room), "reunion"));
        Assert.Equal("birthday", room.Occasion?.Id);
    }

    [Theory]
    [InlineData("birthday")]
    [InlineData("reunion")]
    [InlineData("watch-party")]
    [InlineData("snow-day")]
    public void An_occasion_uses_its_own_questions_first(string id)
    {
        foreach (var game in new[] { "reindeer-quiz", "would-you-rather", "sketchy-santa" })
        {
            var room = NewRoom();
            Assert.Null(room.ChooseOccasion(Captain(room), id));
            var items = Drawn(room, game);
            Assert.NotEmpty(items);
            Assert.All(items.Take(3), i => Assert.True(i.Fits(room.Occasion)));
            Assert.Contains(items, i => i.IsFor(room.Occasion));
            var available = SeedContent.For(game).Count(i => i.IsFor(room.Occasion));
            Assert.Equal(Math.Min(items.Count, available), items.Count(i => i.IsFor(room.Occasion)));
        }
    }

    [Fact]
    public void Game_night_and_christmas_never_see_occasion_questions()
    {
        foreach (var edition in new[] { "party-night", "christmas" })
            foreach (var game in Party.Games.Where(g => !GameCatalog.CreateDefault().Info(g).NeedsFacts))
                Assert.DoesNotContain(Drawn(NewRoom(edition: edition), game), i => i.Tags.Any(Occasion.IsTag));
    }

    [Fact]
    public void Untagged_questions_fill_in_and_other_occasions_never_do()
    {
        // The admin set one birthday dilemma, two plain ones and a reunion one; the game wants six.
        ContentItem Item(string prompt, params string[] tags) => new(Guid.NewGuid(), "would-you-rather", prompt, "B", [], null, tags) { Editions = ["party-night"] };
        var items = new[] { Item("cake", "occasion:birthday"), Item("plain 1"), Item("plain 2"), Item("cousins", "occasion:reunion") };
        var room = NewRoom(new ListContent(items));
        Assert.Null(room.ChooseOccasion(Captain(room), "birthday"));
        Drawn(room, "would-you-rather");
        Assert.Equal(items[..3].Select(i => i.Id).Order(), room.ExportState().UsedContent.Order());
    }

    [Fact]
    public void An_occasion_without_enough_content_is_refused_with_a_reason()
    {
        // The admin's content has birthday questions for one game and two plain items for the rest.
        var items = Party.Games.SelectMany(g => Enumerable.Range(0, 2).Select(n =>
            new ContentItem(Guid.NewGuid(), g, $"{g} {n}", "1", ["a", "b", "c"], null, g == "hot-take" ? ["occasion:birthday"] : []) { Editions = ["party-night"] })).ToArray();
        var room = NewRoom(new ListContent(items));
        Assert.Contains("needs more questions", room.ChooseOccasion(Captain(room), "birthday"));
        Assert.Contains("no questions of its own", room.ChooseOccasion(Captain(room), "reunion"));
        Assert.Equal("game-night", room.Occasion?.Id);
        Assert.Contains("needs more questions", View(room).GetProperty("occasionChoice").GetProperty("options").EnumerateArray().Single(o => o.GetProperty("id").GetString() == "birthday").GetProperty("problem").GetString());
    }

    [Fact]
    public void Snow_day_brings_its_own_games_and_longer_timers()
    {
        double Seconds(string? occasion)
        {
            var clock = new FakeClock();
            var room = NewRoom(clock: clock);
            if (occasion is not null) Assert.Null(room.ChooseOccasion(Captain(room), occasion));
            Assert.Null(room.Configure(Captain(room), ["hot-take"], null));
            Assert.Null(room.StartGame(Captain(room)));
            Assert.Null(room.Advance(Captain(room)));
            return (room.CurrentModule!.PhaseEndsAt!.Value - clock.Now).TotalSeconds;
        }
        Assert.Equal(Seconds(null) * 1.5, Seconds("snow-day"), 1);
        Assert.Equal(Seconds(null), Seconds("birthday"), 1);

        var snow = NewRoom();
        Assert.Null(snow.ChooseOccasion(Captain(snow), "snow-day"));
        var own = Party.Occasions.Single(o => o.Id == "snow-day").Games!;
        Assert.Equal(own, snow.ExportState().Playlist);
        Assert.Null(snow.ChooseOccasion(Captain(snow), "game-night"));
        Assert.Equal(LineUp, snow.ExportState().Playlist);
    }

    [Fact]
    public void Changing_occasion_keeps_a_line_up_the_captain_arranged()
    {
        var room = NewRoom();
        Assert.Null(room.Configure(Captain(room), ["hot-take", "cookie-jar"], null));
        Assert.Null(room.ChooseOccasion(Captain(room), "snow-day"));
        Assert.Equal(["hot-take", "cookie-jar"], room.ExportState().Playlist);
    }

    [Fact]
    public void Switching_theme_resets_the_occasion()
    {
        var room = NewRoom();
        room.OfferEditions([EditionCatalog.Shared.Get("christmas"), Party], null, "test");
        Assert.Null(room.ChooseOccasion(Captain(room), "birthday"));
        Assert.Null(room.ChooseEdition(Captain(room), "christmas"));
        Assert.Null(room.Occasion);
        Assert.Null(room.ChooseEdition(Captain(room), "party-night"));
        Assert.Equal("game-night", room.Occasion?.Id);
    }

    [Fact]
    public void The_occasion_survives_a_restart_and_old_saves_get_the_default()
    {
        var room = NewRoom();
        Assert.Null(room.ChooseOccasion(Captain(room), "snow-day"));
        var json = JsonSerializer.Serialize(room.ExportState());
        Room Back(RoomState s) => Room.Restore(s, GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent());
        Assert.Equal("snow-day", Back(JsonSerializer.Deserialize<RoomState>(json)!).Occasion?.Id);
        Assert.Equal("game-night", Back(room.ExportState() with { Occasion = null }).Occasion?.Id);
        Assert.Equal("game-night", Back(room.ExportState() with { Occasion = "retired" }).Occasion?.Id);
    }

    [Fact]
    public void Every_game_says_how_much_content_it_draws()
    {
        var catalog = GameCatalog.CreateDefault();
        foreach (var players in new[] { 4, 10 })
            foreach (var game in Party.Games.Where(g => !catalog.Info(g).NeedsFacts)) // draws none: see FamilyTreeTests
            {
                var room = NewRoom(players: players);
                Drawn(room, game);
                var need = catalog.ContentNeeded(game, players, new Dictionary<string, int>());
                Assert.Equal(need?.Count ?? 0, room.ExportState().UsedContent.Count);
            }
        Assert.Equal(8, catalog.ContentNeeded("hot-take", 4, new Dictionary<string, int> { ["questions"] = 8 })!.Count); // the admin's setting
        Assert.Equal(10, catalog.ContentNeeded("hot-take", 4, new Dictionary<string, int> { ["questions"] = 99 })!.Count); // within limits
    }

    [Fact]
    public void Occasion_tags_are_checked_and_hidden_from_the_quiz_category()
    {
        Assert.Null(EditionCatalog.Shared.UnknownOccasionTag(["science", "occasion:birthday", "OCCASION:Reunion"]));
        Assert.Equal("occasion:brithday", EditionCatalog.Shared.UnknownOccasionTag(["occasion:brithday"]));
        var all = SeedContent.Packs.SelectMany(p => p.Items).ToList();
        Assert.All(all, i => Assert.Null(EditionCatalog.Shared.UnknownOccasionTag(i.Tags)));
        Assert.DoesNotContain(all.SelectMany(i => i.Topics), Occasion.IsTag);
    }

    [Fact]
    public void The_birthday_song_reaches_the_tv()
    {
        var view = JsonSerializer.SerializeToElement(Party.ClientView(), Web).GetProperty("finaleSongs");
        Assert.Equal("Happy Birthday to You", view.GetProperty("birthday").GetProperty("title").GetString());
        Assert.Single(view.EnumerateObject());
    }

    [Theory]
    [InlineData("\"id\": \"reunion\"", "\"id\": \"birthday\"", "duplicate occasions")]
    [InlineData("\"id\": \"reunion\"", "\"id\": \"Family Reunion\"", "occasion id")]
    [InlineData("\"label\": \"Reunion\"", "\"label\": \"\"", "needs a label")]
    [InlineData("\"games\": [\"shelf-shuffle\"", "\"games\": [\"chess\"", "isn't in the edition's games")]
    [InlineData("G4:0.75 G4:0.25 A4:1", "Z9:1", "bad note")]
    [InlineData("\"blurb\": \"A bit of everything.\"", "\"blurb\": \"x\", \"relaxed\": true", "is the default")]
    public void Bad_occasions_fail_validation(string find, string replace, string expected)
    {
        static string Builtin(string id)
        {
            using var s = typeof(EditionCatalog).Assembly.GetManifestResourceStream($"edition.{id}.json")!;
            return new StreamReader(s).ReadToEnd();
        }
        var json = Builtin("party-night");
        Assert.Contains(find, json);
        var bad = new Regex(Regex.Escape(find)).Replace(json, replace.Replace("$", "$$"), 1);
        Assert.Contains(EditionCatalog.FromJson(Builtin("christmas"), bad).Validate(GameCatalog.CreateDefault()), p => p.Contains(expected));
    }
}
