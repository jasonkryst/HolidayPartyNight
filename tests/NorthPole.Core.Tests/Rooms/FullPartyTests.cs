using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Games.FamilyTree;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;
using Xunit.Abstractions;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>Issue #10: every game must run start to finish with a full party of <see cref="Room.MaxPlayers"/>.</summary>
public class FullPartyTests(ITestOutputHelper output)
{
    private sealed class SeedSource : IContentSource
    {
        public IReadOnlyList<ContentItem> GetItems(string gameType) => SeedContent.For(gameType);
    }

    public static TheoryData<string> Games()
    {
        var data = new TheoryData<string>();
        foreach (var g in GameCatalog.CreateDefault().All) data.Add(g.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void Every_game_finishes_with_a_full_party(string gameId)
    {
        var info = GameCatalog.CreateDefault().Info(gameId);
        // Family facts belong to Party Night's reunion; everything else runs in the default edition.
        var h = new Harness(new SeedSource(), edition: info.NeedsFacts ? EditionCatalog.Shared.Get("party-night") : null)
            .WithPlayers(Enumerable.Range(1, Room.MaxPlayers).Select(i => $"Elf{i}").ToArray());
        Assert.Equal(Room.MaxPlayers, h.Room.Players.Count);
        if (info.NeedsFacts) Assert.Null(h.Room.ChooseOccasion(h.Players[0].Id, "reunion"));
        if (info.NeedsGuest) Assert.Null(h.Room.SetGuest(h.Players[0].Id, h.Players[^1].Id));
        if (info.NeedsFacts)
            Assert.Null(h.Room.SetFamilyFacts(h.Players[0].Id, Enumerable.Range(1, 4).Select(i => new FamilyFact($"Question-{i}?", $"Right-{i}", $"Wrong-{i}a", $"Wrong-{i}b")).ToList()));
        h.StartGame(gameId);

        // Nobody does anything: every phase must still time out, and every view must build, for all 16 phones.
        var seconds = 0;
        while (h.Room.Stage == RoomStage.Playing && seconds < 60 * 60)
        {
            h.Wait(5);
            seconds += 5;
            if (seconds % 30 == 0)
            {
                JsonSerializer.SerializeToElement(h.Room.HostView());
                foreach (var p in h.Players) JsonSerializer.SerializeToElement(h.Room.PlayerView(p.Id));
            }
        }
        output.WriteLine($"{gameId}: {seconds / 60.0:F1} min with {Room.MaxPlayers} idle players");
        Assert.NotEqual(RoomStage.Playing, h.Room.Stage);
    }
}
