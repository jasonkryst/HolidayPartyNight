using System.Reflection;
using System.Text.Json;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Editions;

/// <summary>Editions are data: their look, sound, music and avatars come from the file, and a party keeps its edition.</summary>
public class EditionDataTests
{
    private static string Builtin(string id)
    {
        using var s = typeof(EditionCatalog).Assembly.GetManifestResourceStream($"edition.{id}.json")!;
        return new StreamReader(s).ReadToEnd();
    }

    /// <summary>A brand-new edition made only by editing a copy of Party Night's file.</summary>
    private static string Spring(Func<string, string>? tweak = null)
    {
        var json = Builtin("party-night")
            .Replace("\"id\": \"party-night\"", "\"id\": \"spring-fling\"")
            .Replace("\"name\": \"Party Night\"", "\"name\": \"Spring Fling\"")
            .Replace("\"backdrop\": \"confetti\"", "\"backdrop\": \"petals\"")
            .Replace("\"pine\": \"#1b1f4a\"", "\"pine\": \"#2d5a3d\"")
            .Replace("\"calendar\": null", "\"calendar\": { \"anchor\": \"easter\", \"start\": \"easter-14d\", \"end\": \"easter+1d\" }");
        return tweak is null ? json : tweak(json);
    }

    private static IReadOnlyList<string> Problems(string edition) =>
        EditionCatalog.FromJson(Builtin("christmas"), edition).Validate(GameCatalog.CreateDefault());

    [Fact]
    public void A_new_edition_needs_only_its_file()
    {
        var catalog = EditionCatalog.FromJson(Builtin("christmas"), Builtin("party-night"), Spring());
        Assert.Empty(catalog.Validate(GameCatalog.CreateDefault()));

        var spring = catalog.Get("spring-fling");
        Assert.Equal("petals", spring.Look.Backdrop);
        Assert.Equal("#2d5a3d", spring.Look.Colors!["pine"]);
        Assert.Equal("spring-fling", new EditionResolver(catalog).Resolve(EditionSettings.Default, new DateOnly(2027, 3, 20), DateTimeOffset.UnixEpoch).Edition.Id);

        var room = new Room("TEST", GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent(), edition: spring);
        var bo = room.Join("Bo", null).Player!;
        Assert.Contains(bo.Avatar, spring.Avatars);
        var view = JsonSerializer.SerializeToElement(spring.ClientView());
        Assert.Equal("petals", view.GetProperty("look").GetProperty("Backdrop").GetString());
        Assert.True(view.GetProperty("music").GetArrayLength() > 0);
        Assert.Equal(spring.Avatars.Count, view.GetProperty("avatarArt").GetArrayLength());
    }

    [Theory]
    [InlineData("christmas")]
    [InlineData("party-night")]
    public void A_full_party_gets_a_different_avatar_each(string editionId)
    {
        var edition = EditionCatalog.Shared.Get(editionId);
        var room = new Room("TEST", GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent(), edition: edition);
        for (var i = 0; i < Room.MaxPlayers; i++) Assert.True(room.Join($"Elf{i}", null).Ok);
        Assert.Equal(Room.MaxPlayers, room.Players.Select(p => p.Avatar).Distinct().Count());
        Assert.All(room.Players, p => Assert.Contains(p.Avatar, edition.Avatars));
    }

    [Fact]
    public void An_edition_with_fewer_avatars_than_seats_is_a_problem()
    {
        // Drop Party Night's last avatar: one seat short of a full party.
        var short1 = Spring(j => j.Replace(",\n    {\"id\": \"panda\", \"emoji\": \"🐼\", \"label\": \"Panda\", \"color\": \"#4A4A4A\"}", ""));
        Assert.Contains(Problems(short1), p => p.Contains($"needs at least {Room.MaxPlayers} avatars"));
        Assert.DoesNotContain(Problems(Spring()), p => p.Contains("avatars"));
    }

    [Fact]
    public void Built_in_looks_keep_todays_presentation()
    {
        var christmas = EditionCatalog.Shared.Get("christmas");
        Assert.Equal(new EditionLook(), christmas.Look with { Colors = null }); // snow, ornaments, bells
        Assert.Null(christmas.Look.Colors);                                    // tokens.css defaults
        Assert.Equal(["Jingle Bells (chorus)", "Deck the Halls", "We Wish You a Merry Christmas"], christmas.Music.Select(s => s.Title));
        Assert.Equal(("reindeer", "🦌", "#C42B3A"), christmas.AvatarArt.Select(a => (a.Id, a.Emoji, a.Color)).First(a => a.Id == "reindeer"));

        var party = EditionCatalog.Shared.Get("party-night");
        Assert.Equal(("confetti", "balloons", "pops"), (party.Look.Backdrop, party.Look.ScoreRail, party.Look.Sounds));
        Assert.Equal(EditionLook.ColorTokens.Order(), party.Look.Colors!.Keys.Order());

        // Every avatar any edition uses has art, so old games keep their faces.
        var art = EditionCatalog.Shared.AllAvatarArt;
        Assert.All(EditionCatalog.Shared.All.SelectMany(e => e.Avatars), id => Assert.True(art.ContainsKey(id)));
    }

    [Theory]
    [InlineData("\"pine\": \"#2d5a3d\"", "\"pine\": \"red;background:url(x)\"", "must be a hex colour")]
    [InlineData("\"pine\": \"#2d5a3d\"", "\"background-image\": \"#2d5a3d\"", "unknown colour")]
    [InlineData("\"backdrop\": \"petals\"", "\"backdrop\": \"lava\"", "unknown backdrop")]
    [InlineData("\"sounds\": \"pops\"", "\"sounds\": \"https://evil.example/a.mp3\"", "unknown sounds")]
    [InlineData("\"scoreRail\": \"balloons\"", "\"scoreRail\": \"rockets\"", "unknown scoreRail")]
    [InlineData("\"notes\": \"E4:1 ", "\"notes\": \"H9:1 ", "bad note")]
    [InlineData("\"bpm\": 132", "\"bpm\": 9000", "bpm must be")]
    [InlineData("\"color\": \"#FF6B6B\"", "\"color\": \"url(javascript:x)\"", "colour must be a hex colour")]
    [InlineData("{\"id\": \"balloon\"", "{\"id\": \"Bad Id!\"", "avatar id")]
    [InlineData("\"art\": \"hoop\"", "\"art\": \"lava\"", "no art style 'lava'")]
    [InlineData("\"shelfItems\": \"🎂 🎈", "\"shelfItems\": \"🎂 🎂 🎂\", \"x\": \"🎈", "shelfItems")]
    public void Bad_looks_are_rejected(string find, string replace, string expected)
    {
        var json = Spring(j => j.Replace(find, replace));
        Assert.NotEqual(Spring(), json); // the edit applied
        Assert.Contains(Problems(json), p => p.Contains(expected));
    }

    [Fact]
    public void An_edition_without_music_or_game_names_is_rejected()
    {
        var silent = Spring(j => System.Text.RegularExpressions.Regex.Replace(j, "\"music\": \\[[^\\]]*\\]", "\"music\": []"));
        Assert.Contains(Problems(silent), p => p.Contains("at least one song"));

        var unnamed = Spring(j => j.Replace("\"name\": \"Quick Quiz\",", ""));
        Assert.Contains(Problems(unnamed), p => p.Contains("needs a name in \"skins\""));
    }

    [Fact]
    public void A_party_keeps_its_edition_past_the_midnight_handover()
    {
        // Christmas runs through Jan 6; at midnight the calendar hands over to Party Night.
        var resolver = new EditionResolver(EditionCatalog.Shared);
        var clock = new FakeClock { Now = new DateTimeOffset(2027, 1, 6, 23, 59, 0, TimeSpan.Zero) };
        var decided = resolver.Resolve(EditionSettings.Default, DateOnly.FromDateTime(clock.Now.Date), clock.Now).Edition;
        Assert.Equal("christmas", decided.Id);

        var room = new Room("TEST", GameCatalog.CreateDefault(), clock, new EmptyContent(), edition: decided);
        var host = room.Join("Hal", null).Player!;
        room.Join("Bo", null);
        room.Join("Cy", null);
        Assert.Null(room.StartGame(host.Id));

        clock.Advance(120); // 00:01 on Jan 7
        for (var i = 0; i < 20; i++) { room.Tick(); clock.Advance(1); }
        Assert.Equal("party-night", resolver.Resolve(EditionSettings.Default, DateOnly.FromDateTime(clock.Now.Date), clock.Now).Edition.Id);
        Assert.Equal("christmas", room.Edition.Id);
        Assert.Equal("christmas", JsonSerializer.SerializeToElement(room.HostView()).GetProperty("edition").GetString());

        // …and through a server restart after midnight.
        var back = Room.Restore(room.ExportState(), GameCatalog.CreateDefault(), clock, new EmptyContent());
        Assert.Equal("christmas", back.Edition.Id);
    }

    [Fact]
    public void A_restored_room_keeps_its_players_avatars()
    {
        var party = EditionCatalog.Shared.Get("party-night");
        var room = new Room("TEST", GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent(), edition: party);
        var avatars = new[] { "Hal", "Bo", "Cy" }.Select(n => room.Join(n, null).Player!.Avatar).ToList();

        var back = Room.Restore(room.ExportState(), GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent());
        Assert.Equal("party-night", back.Edition.Id);
        Assert.Equal(avatars, back.ExportState().Players.Select(p => p.Avatar));
        Assert.All(avatars, a => Assert.True(party.IsAvatar(a)));
    }

    [Fact]
    public void Every_game_has_a_neutral_name_for_admin_pages()
    {
        var catalog = GameCatalog.CreateDefault();
        var christmassy = new[] { "christmas", "santa", "elf", "elves", "reindeer", "sleigh", "snow", "cocoa", "naughty", "merry", "chimney", "cookie", "gift" };
        foreach (var g in catalog.ContentTypes.Concat(catalog.All).DistinctBy(g => g.Id))
        {
            Assert.True(GameCatalog.Kinds.ContainsKey(g.Id) || g.Id.StartsWith("ticker-"), $"{g.Id} has no neutral name in GameCatalog.Kinds");
            Assert.DoesNotContain(christmassy, w => g.Kind.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        }
        // Editions keep the kind when they rename a game.
        var quiz = catalog.Info("reindeer-quiz");
        Assert.Equal("Trivia quiz", EditionCatalog.Shared.Get("party-night").Skin(quiz).Kind.Name);
        Assert.Equal("Quick Quiz", EditionCatalog.Shared.Get("party-night").Skin(quiz).Name);
    }

    [Fact]
    public void The_bluffing_game_is_Tinsel_Tales_at_Christmas_and_Bluff_Buffet_at_Party_Night()
    {
        var game = GameCatalog.CreateDefault().Info(NorthPole.Core.Games.FibbingElves.FibbingElvesGame.GameId);
        Assert.Equal("fibbing-elves", game.Id); // the id stays, so saved parties and settings still match
        Assert.Equal("Tinsel Tales", EditionCatalog.Shared.Get("christmas").Skin(game).Name);
        Assert.Equal("Bluff Buffet", EditionCatalog.Shared.Get("party-night").Skin(game).Name);
    }

    [Theory]
    [InlineData("christmas")]
    [InlineData("party-night")]
    public void No_game_is_named_after_its_old_fibbing_name(string edition)
    {
        // #203: the old name sat too close to a well-known party game.
        var e = EditionCatalog.Shared.Get(edition);
        foreach (var g in GameCatalog.CreateDefault().All.Select(e.Skin))
            Assert.DoesNotContain("fib", g.Name, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- cheers (#247)

    [Fact]
    public void Every_edition_has_a_different_cheer_for_every_seat()
    {
        foreach (var e in EditionCatalog.Shared.All)
        {
            Assert.True(e.Cheers.Count >= Room.MaxPlayers, $"{e.Id} has {e.Cheers.Count} cheers");
            Assert.Equal(e.Cheers.Count, e.Cheers.Select(c => c.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.DoesNotContain(e.Cheers, c => e.Awards.Values.Any(a => a.Title == c.Title));
        }
    }

    [Theory]
    [InlineData("{ \"icon\": \"🎶\", \"title\": \"Happy Hummer\", \"why\": \"Brought the good vibes.\" }", "", "needs at least 16 cheers")]
    [InlineData("\"title\": \"Happy Hummer\"", "\"title\": \"Best Laugh\"", "cheer 'Best Laugh' twice")]
    [InlineData("\"title\": \"Happy Hummer\"", "\"title\": \"Guest of Honor\"", "is also an award")]
    [InlineData("\"title\": \"Happy Hummer\"", "\"title\": \"\"", "needs an icon, a title")]
    public void Bad_cheers_fail_validation(string find, string replace, string expected)
    {
        // Party Night has 18 cheers: drop three so a fourth missing one leaves 15.
        var json = Builtin("party-night");
        if (expected.StartsWith("needs at least"))
            foreach (var t in new[] { "Wild Card", "Ray of Sunshine", "Good Sport" })
                json = System.Text.RegularExpressions.Regex.Replace(json, @"\s*\{ ""icon"": ""[^""]+"", ""title"": """ + t + @"""[^}]*\},?", "");
        Assert.Contains(find, json);
        var bad = json.Replace(find, replace);
        if (replace == "") bad = System.Text.RegularExpressions.Regex.Replace(bad, @",(\s*)\]", "$1]"); // no trailing comma
        Assert.Contains(Problems(bad), p => p.Contains(expected));
    }
}
