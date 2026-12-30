using System.Text.Json;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>Issue #10: extra screens watch the party with their own token and can't take it over.</summary>
public class WatchScreenTests
{
    [Fact]
    public void Watch_token_is_random_and_not_the_host_token()
    {
        var a = new Harness().Room;
        var b = new Harness().Room;
        Assert.Matches("^[0-9a-f]{32}$", a.WatchToken);
        Assert.NotEqual(a.HostToken, a.WatchToken);
        Assert.NotEqual(a.WatchToken, b.WatchToken);
    }

    [Fact]
    public void Each_token_only_opens_its_own_door()
    {
        var room = new Harness().Room;
        Assert.True(room.IsWatchToken(room.WatchToken));
        Assert.True(room.IsHostToken(room.HostToken));
        Assert.False(room.IsHostToken(room.WatchToken)); // a shared watch link never runs the party
        Assert.False(room.IsWatchToken(room.HostToken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public void Wrong_or_missing_tokens_are_refused(string? given)
    {
        var room = new Harness().Room;
        Assert.False(room.IsWatchToken(given));
        Assert.False(room.IsHostToken(given));
        Assert.False(room.IsWatchToken(room.WatchToken[..^1])); // a prefix isn't enough
        Assert.False(room.IsWatchToken(room.WatchToken.ToUpperInvariant()));
    }

    [Fact]
    public void Extra_screens_are_limited_and_free_their_seat_when_they_leave()
    {
        var room = new Harness().Room;
        for (var i = 0; i < Room.MaxWatchScreens; i++) Assert.True(room.TryAddWatchScreen());
        Assert.False(room.TryAddWatchScreen());
        Assert.Equal(Room.MaxWatchScreens, room.WatchScreens);

        room.RemoveWatchScreen();
        Assert.True(room.TryAddWatchScreen());
    }

    [Fact]
    public void Leaving_more_often_than_joining_never_goes_negative()
    {
        var room = new Harness().Room;
        room.RemoveWatchScreen();
        room.RemoveWatchScreen();
        Assert.Equal(0, room.WatchScreens);
        for (var i = 0; i < Room.MaxWatchScreens; i++) Assert.True(room.TryAddWatchScreen());
        Assert.False(room.TryAddWatchScreen());
    }

    [Fact]
    public void Seats_are_counted_safely_from_many_connections_at_once()
    {
        var room = new Harness().Room;
        var taken = 0;
        Parallel.For(0, 200, _ => { if (room.TryAddWatchScreen()) Interlocked.Increment(ref taken); });
        Assert.Equal(Room.MaxWatchScreens, taken);
        Assert.Equal(Room.MaxWatchScreens, room.WatchScreens);
    }

    [Fact]
    public void Watch_link_survives_a_server_restart()
    {
        var room = new Harness().Room;
        var back = Room.Restore(room.ExportState(), GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent());
        Assert.Equal(room.WatchToken, back.WatchToken);
        Assert.Equal(room.HostToken, back.HostToken);
    }

    [Fact]
    public void Saves_from_before_watch_screens_get_a_fresh_token()
    {
        var state = new Harness().Room.ExportState() with { WatchToken = null };
        var back = Room.Restore(state, GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent());
        Assert.Matches("^[0-9a-f]{32}$", back.WatchToken);
        Assert.NotEqual(back.HostToken, back.WatchToken);
    }

    [Fact]
    public void The_screens_view_never_carries_either_token()
    {
        var h = new Harness().WithPlayers("Hal", "Bo");
        var tv = JsonSerializer.Serialize(h.Room.HostView());
        Assert.DoesNotContain(h.Room.HostToken, tv);
        Assert.DoesNotContain(h.Room.WatchToken, tv);
        foreach (var p in h.Players) Assert.DoesNotContain(h.Room.WatchToken, JsonSerializer.Serialize(h.Room.PlayerView(p.Id)));
    }
}
