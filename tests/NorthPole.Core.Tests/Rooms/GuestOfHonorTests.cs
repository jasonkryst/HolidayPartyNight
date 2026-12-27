using System.Text.Json;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

public class GuestOfHonorTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly FakeClock _clock = new();
    private readonly Room _room;
    private readonly Guid _host, _guest, _friend;

    public GuestOfHonorTests()
    {
        _room = new Room("TEST", GameCatalog.CreateDefault(), _clock, new EmptyContent(), random: new Random(7), edition: EditionCatalog.Shared.Get("party-night"));
        foreach (var n in new[] { "Hal", "Bo", "Cy" }) _room.Join(n, null);
        var ids = _room.Players.OrderBy(p => p.JoinOrder).Select(p => p.Id).ToList();
        (_host, _guest, _friend) = (ids[0], ids[1], ids[2]);
    }

    private static JsonElement Tv(Room room) => JsonSerializer.SerializeToElement(room.HostView(), Web);
    private JsonElement Tv() => Tv(_room);
    private static Guid? GuestOf(JsonElement view) => view.GetProperty("guestId") is { ValueKind: JsonValueKind.String } g ? g.GetGuid() : null;
    private string[] Wall() => Tv().GetProperty("spotlight") is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().Select(s => s.GetProperty("text").GetString()!).ToArray() : [];
    private void ToScores()
    {
        if (_room.Stage == RoomStage.Lobby) { _room.Configure(_host, ["snowball-showdown", "chimney-drop"], null); Assert.Null(_room.StartGame(_host)); }
        for (var i = 0; i < 200 && _room.Stage != RoomStage.RoundResults; i++) _room.Advance(_host);
        Assert.Equal(RoomStage.RoundResults, _room.Stage);
    }
    private string? Shout(Guid from, string text, bool anonymous = false)
    {
        _clock.Advance(Room.NoteCooldown.TotalSeconds);
        return _room.SendSpotlight(from, text, anonymous);
    }

    [Fact]
    public void The_host_sets_moves_and_clears_the_one_guest()
    {
        Assert.Null(GuestOf(Tv()));
        Assert.Null(_room.SetGuest(_host, _guest));
        Assert.Equal(_guest, GuestOf(Tv()));
        Assert.Equal(_guest, GuestOf(JsonSerializer.SerializeToElement(_room.PlayerView(_friend), Web)));
        Assert.Null(_room.SetGuest(_host, _host)); // the host can be the guest
        Assert.Equal(_host, GuestOf(Tv()));
        Assert.Null(_room.SetGuest(_host, null));
        Assert.Null(GuestOf(Tv()));
    }

    [Fact]
    public void Nobody_else_can_choose_and_the_guest_must_be_a_player()
    {
        Assert.NotNull(_room.SetGuest(_guest, _guest));
        Assert.NotNull(_room.SetGuest(Guid.NewGuid(), _guest));
        Assert.NotNull(_room.SetGuest(_host, Guid.NewGuid()));
        Assert.NotNull(_room.SetGuest(_host, Guid.Empty));
        Assert.Null(GuestOf(Tv()));
    }

    [Fact]
    public void Can_change_mid_party_but_not_after_it()
    {
        ToScores();
        Assert.Null(_room.SetGuest(_host, _guest));
        _room.EndGame(_host);
        Assert.NotNull(_room.SetGuest(_host, _friend));
        Assert.Equal(_guest, GuestOf(Tv()));
        Assert.Null(_room.PlayAgain(_host));
        Assert.Equal(_guest, GuestOf(Tv())); // still their day
    }

    [Fact]
    public void A_removed_guest_loses_the_crown()
    {
        _room.SetGuest(_host, _guest);
        Assert.True(_room.Kick(_host, _guest));
        Assert.Null(GuestOf(Tv()));
        Assert.NotNull(Shout(_friend, "Hello?"));
    }

    [Fact]
    public void Shout_outs_show_on_the_tv_between_games_and_reach_the_guest()
    {
        _room.SetGuest(_host, _guest);
        Assert.Null(Shout(_friend, "  Happy birthday!  "));
        Assert.Null(Shout(_host, "From a fan", anonymous: true));
        Assert.Equal(JsonValueKind.Null, Tv().GetProperty("spotlight").ValueKind); // not in the lobby
        ToScores();
        Assert.Equal(["Happy birthday!", "From a fan"], Wall());
        var wall = Tv().GetProperty("spotlight");
        Assert.Equal("Cy", wall[0].GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, wall[1].GetProperty("from").ValueKind);
        Assert.Equal(JsonValueKind.Null, wall[1].GetProperty("avatar").ValueKind);
        var inbox = JsonSerializer.Serialize(_room.PlayerView(_guest), Web);
        Assert.Contains("Happy birthday!", inbox);
        Assert.DoesNotContain("Happy birthday!", JsonSerializer.Serialize(_room.PlayerView(_host), Web));
    }

    [Fact]
    public void Shout_outs_follow_the_rules_for_notes()
    {
        Assert.NotNull(Shout(_friend, "No guest yet"));
        _room.SetGuest(_host, _guest);
        Assert.NotNull(Shout(_guest, "Me!"));
        Assert.NotNull(Shout(_friend, "   "));
        Assert.NotNull(Shout(Guid.NewGuid(), "stranger"));
        Assert.Null(Shout(_friend, new string('x', 500)));
        Assert.NotNull(_room.SendSpotlight(_friend, "again", false));             // one wait shared by
        Assert.NotNull(_room.SendNote(_friend, null, "and again", false));        // both kinds of note
        for (var i = 0; i < Room.SpotlightKept + 5; i++) Assert.Null(Shout(_friend, $"#{i}"));
        ToScores();
        Assert.Equal(Room.SpotlightKept, Wall().Length);
        Assert.All(Wall(), t => Assert.True(t.Length <= Room.MaxNoteLength));
    }

    [Fact]
    public void Private_notes_to_the_guest_never_reach_the_wall()
    {
        _room.SetGuest(_host, _guest);
        Assert.Null(_room.SendNote(_friend, _guest, "just between us", false));
        ToScores();
        Assert.DoesNotContain("just between us", JsonSerializer.Serialize(_room.HostView(), Web));
    }

    [Fact]
    public void A_new_guest_gets_a_clean_wall()
    {
        _room.SetGuest(_host, _guest);
        Shout(_friend, "Happy birthday Bo");
        _room.SetGuest(_host, _host);
        ToScores();
        Assert.Empty(Wall());
    }

    [Fact]
    public void The_guest_gets_an_award_whoever_wins()
    {
        _room.SetGuest(_host, _guest);
        ToScores();
        _room.EndGame(_host);
        var award = Tv().GetProperty("awards").EnumerateArray().First();
        Assert.Equal(EditionCatalog.Shared.Get("party-night").Awards["guest"].Title, award.GetProperty("title").GetString());
        Assert.Equal("Bo", award.GetProperty("player").GetProperty("name").GetString());
    }

    [Fact]
    public void Without_a_guest_there_is_no_such_award()
    {
        ToScores();
        _room.EndGame(_host);
        Assert.DoesNotContain("Guest of Honor", Tv().GetProperty("awards").GetRawText());
    }

    [Fact]
    public void The_guest_and_the_wall_survive_a_restart()
    {
        _room.SetGuest(_host, _guest);
        Shout(_friend, "Happy birthday!");
        ToScores();
        var saved = JsonSerializer.Deserialize<RoomState>(JsonSerializer.Serialize(_room.ExportState()))!;
        var back = Room.Restore(saved, GameCatalog.CreateDefault(), _clock, new EmptyContent());
        Assert.Equal(_guest, GuestOf(Tv(back)));
        Assert.Contains("Happy birthday!", Tv(back).GetProperty("spotlight").GetRawText());

        _room.EndGame(_host);
        back = Room.Restore(_room.ExportState(), GameCatalog.CreateDefault(), _clock, new EmptyContent());
        Assert.Contains("Guest of Honor", Tv(back).GetProperty("awards").GetRawText());
    }

    [Fact]
    public void A_save_from_before_guests_still_loads()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(_room.ExportState()))!.AsObject();
        json.Remove("Guest"); json.Remove("Spotlight");
        var back = Room.Restore(json.Deserialize<RoomState>()!, GameCatalog.CreateDefault(), _clock, new EmptyContent());
        Assert.Null(GuestOf(Tv(back)));
    }
}
