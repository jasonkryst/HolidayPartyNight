using System.Text.Json;
using NorthPole.Core.Games;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Rooms;

/// <summary>#240: the room shows a defending champion only while they're in it, per edition.</summary>
public class ChampionTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static JsonElement Tv(Room r) => JsonSerializer.SerializeToElement(r.HostView(), Web);
    private static JsonElement Phone(Room r, Guid p) => JsonSerializer.SerializeToElement(r.PlayerView(p), Web);
    private static readonly DateTimeOffset LastChristmas = new(2025, 12, 25, 22, 0, 0, TimeSpan.Zero);

    private static (Harness H, Guid Ann, Guid Bo) Party()
    {
        var h = new Harness().WithPlayers("Ann", "Bo", "Cy");
        var (ann, bo) = (Guid.NewGuid(), Guid.NewGuid());
        h.Room.SetProfile(h.P("Ann").Id, ann);
        h.Room.SetProfile(h.P("Bo").Id, bo);
        return (h, ann, bo);
    }

    [Fact]
    public void The_champion_shows_on_the_TV_and_every_phone_with_when_they_won()
    {
        var (h, _, bo) = Party();
        h.Room.SetChampions([new Champion("christmas", bo, LastChristmas)]);
        foreach (var view in new[] { Tv(h.Room), Phone(h.Room, h.P("Cy").Id) })
        {
            var c = view.GetProperty("champion");
            Assert.Equal(h.P("Bo").Id, c.GetProperty("id").GetGuid());
            Assert.Equal("Christmas 2025", c.GetProperty("since").GetString());
        }
        Assert.Contains(Tv(h.Room).GetProperty("news").EnumerateArray(), n => n.GetProperty("text").GetString()!.Contains("Bo is back to defend the title"));
    }

    [Fact]
    public void No_champion_when_none_was_found_or_they_left()
    {
        var (h, ann, _) = Party();
        Assert.Equal(JsonValueKind.Null, Tv(h.Room).GetProperty("champion").ValueKind);
        // A champion whose profile isn't in the room (they left, or deleted their record).
        h.Room.SetChampions([new Champion("christmas", Guid.NewGuid(), LastChristmas)]);
        Assert.Equal(JsonValueKind.Null, Tv(h.Room).GetProperty("champion").ValueKind);
        h.Room.SetChampions([new Champion("christmas", ann, LastChristmas)]);
        h.Room.ForgetProfile(ann);
        Assert.Equal(JsonValueKind.Null, Tv(h.Room).GetProperty("champion").ValueKind);
    }

    [Fact]
    public void Changing_the_theme_changes_whose_title_is_on_the_line()
    {
        var (h, ann, bo) = Party();
        h.Room.SetChampions([new Champion("christmas", ann, LastChristmas), new Champion("party-night", bo, LastChristmas.AddMonths(6))]);
        Assert.Equal(h.P("Ann").Id, Tv(h.Room).GetProperty("champion").GetProperty("id").GetGuid());
        h.Room.OfferEditions(NorthPole.Core.Editions.EditionCatalog.Shared.All, "christmas", "test");
        Assert.Null(h.Room.ChooseEdition(h.P("Ann").Id, "party-night"));
        var c = Tv(h.Room).GetProperty("champion");
        Assert.Equal(h.P("Bo").Id, c.GetProperty("id").GetGuid());
        Assert.StartsWith("Party Night", c.GetProperty("since").GetString());
    }

    [Fact]
    public void The_champion_survives_a_restart()
    {
        var (h, _, bo) = Party();
        h.Room.SetChampions([new Champion("christmas", bo, LastChristmas)]);
        var back = Room.Restore(h.Room.ExportState(), GameCatalog.CreateDefault(), new FakeClock(), new EmptyContent());
        Assert.Equal(h.P("Bo").Id, Tv(back).GetProperty("champion").GetProperty("id").GetGuid());
    }

    [Fact]
    public void The_room_lists_its_phone_profiles_once_each()
    {
        var (h, ann, bo) = Party();
        h.Room.SetProfile(h.P("Cy").Id, ann); // same phone, second seat
        Assert.Equal(new[] { ann, bo }.Order(), h.Room.ProfileIds().Order());
    }
}
