using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>Questions a player saw at their recent parties are kept for last.</summary>
public class SeenBeforeTests
{
    private const string Game = "would-you-rather"; // draws 6

    private sealed class DrawObserver : IRoomObserver
    {
        public List<Guid> Drawn { get; } = [];
        public void ContentDrawn(Room room, IReadOnlyList<Guid> contentIds) => Drawn.AddRange(contentIds);
    }

    private static ContentItem[] Items(int count, params string[] tags) =>
        Enumerable.Range(0, count).Select(n => new ContentItem(Guid.NewGuid(), Game, $"A{n}", $"B{n}", [], null, tags)).ToArray();

    private static (Room Room, DrawObserver Observer, List<Player> Players) Party(ContentItem[] items, string edition)
    {
        var observer = new DrawObserver();
        var room = new Room("TEST", GameCatalog.CreateDefault(), new FakeClock(), new ListContent(items), observer, new Random(3), edition: EditionCatalog.Shared.Get(edition));
        return (room, observer, new[] { "Ann", "Bo", "Cy" }.Select(n => room.Join(n, null).Player!).ToList());
    }

    private static void Play(Room room, Player captain)
    {
        Assert.Null(room.Configure(captain.Id, [Game], null));
        Assert.Null(room.StartGame(captain.Id));
        Assert.Null(room.Advance(captain.Id));
    }

    [Theory]
    [InlineData("christmas")]
    [InlineData("party-night")]
    public void Skips_what_any_player_saw_recently_in_every_edition(string edition)
    {
        var items = Items(16);
        var (room, observer, players) = Party(items, edition);
        room.SetSeenBefore(players[0].Id, items[..6].Select(i => i.Id));
        room.SetSeenBefore(players[2].Id, items[4..10].Select(i => i.Id));
        Play(room, players[0]);
        Assert.Equal(items[10..].Select(i => i.Id).Order(), observer.Drawn.Order());
    }

    [Fact]
    public void Runs_a_full_round_when_everything_has_been_seen()
    {
        var items = Items(6);
        var (room, observer, players) = Party(items, "party-night");
        foreach (var p in players) room.SetSeenBefore(p.Id, items.Select(i => i.Id));
        Play(room, players[0]);
        Assert.Equal(items.Select(i => i.Id).Order(), observer.Drawn.Order());
    }

    [Fact]
    public void Falls_back_to_what_the_fewest_players_saw()
    {
        var items = Items(8);
        var (room, observer, players) = Party(items, "party-night");
        // 2 new, 4 seen by one player, 2 seen by all three: the round needs 6.
        foreach (var p in players) room.SetSeenBefore(p.Id, items[..2].Select(i => i.Id));
        room.SetSeenBefore(players[1].Id, items[..6].Select(i => i.Id));
        Play(room, players[0]);
        Assert.Equal(items[2..].Select(i => i.Id).Order(), observer.Drawn.Order());
    }

    [Fact]
    public void New_beats_the_occasions_own_questions()
    {
        var birthday = Items(6, "occasion:birthday");
        var plain = Items(12);
        var (room, observer, players) = Party([.. birthday, .. plain], "party-night");
        Assert.Null(room.ChooseOccasion(players[0].Id, "birthday"));
        room.SetSeenBefore(players[1].Id, birthday[..4].Select(i => i.Id));
        Play(room, players[0]);
        Assert.DoesNotContain(observer.Drawn, id => birthday[..4].Any(b => b.Id == id));
        Assert.All(birthday[4..], b => Assert.Contains(b.Id, observer.Drawn));
    }

    [Fact]
    public void Someone_who_left_no_longer_counts()
    {
        var items = Items(6);
        var (room, observer, players) = Party([.. items, .. Items(3)], "party-night");
        room.SetSeenBefore(players[2].Id, items.Select(i => i.Id));
        Assert.True(room.Kick(players[0].Id, players[2].Id));
        room.SetSeenBefore(players[2].Id, items.Select(i => i.Id)); // a late answer from the database
        room.SetSeenBefore(Guid.NewGuid(), items.Select(i => i.Id));
        Play(room, players[0]);
        Assert.Equal(6, observer.Drawn.Count);
    }
}
