using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>Someone deletes their record while they're in a party.</summary>
public class ForgetProfileTests
{
    private readonly Guid _ann = Guid.NewGuid(), _bo = Guid.NewGuid();

    private Harness Party()
    {
        var h = new Harness().WithPlayers("Ann", "Bo");
        h.Room.SetProfile(h.P("Ann").Id, _ann);
        h.Room.SetProfile(h.P("Bo").Id, _bo);
        return h;
    }

    [Fact]
    public void Only_their_own_seat_is_unlinked_and_they_keep_it()
    {
        var h = Party();
        Assert.Null(h.Room.ForgetProfile(_ann)); // in the lobby: no game under way
        Assert.Null(h.Room.FindPlayer(h.P("Ann").Id)!.ProfileId);
        Assert.Equal(_bo, h.Room.FindPlayer(h.P("Bo").Id)!.ProfileId);
        Assert.Equal("Ann", h.Room.FindPlayer(h.P("Ann").Id)!.Name);
        Assert.DoesNotContain(h.Room.ExportState().Players, p => p.ProfileId == _ann); // nor in the saved copy
    }

    [Fact]
    public void Mid_game_it_says_which_game_and_a_new_profile_can_take_the_seat()
    {
        var h = Party().StartGame("cookie-jar");
        Assert.Equal(h.Room.GameId, h.Room.ForgetProfile(_ann));
        var next = Guid.NewGuid();
        h.Room.SetProfile(h.P("Ann").Id, next);
        Assert.Equal(next, h.Room.FindPlayer(h.P("Ann").Id)!.ProfileId);
    }

    [Fact]
    public void A_finished_party_is_in_the_past()
    {
        var h = Party().StartGame("cookie-jar");
        Assert.Null(h.Room.EndGame(h.P("Ann").Id));
        Assert.Equal(RoomStage.Finished, h.Room.Stage);
        Assert.Null(h.Room.ForgetProfile(_ann));
        Assert.Null(h.Room.FindPlayer(h.P("Ann").Id)!.ProfileId);
    }

    [Fact]
    public void An_unknown_profile_changes_nothing()
    {
        var h = Party().StartGame("cookie-jar");
        Assert.Null(h.Room.ForgetProfile(Guid.NewGuid()));
        Assert.Equal((_ann, _bo), (h.Room.FindPlayer(h.P("Ann").Id)!.ProfileId, h.Room.FindPlayer(h.P("Bo").Id)!.ProfileId));
    }
}
