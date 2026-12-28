using System.Text.Json;
using NorthPole.Core.Editions;
using NorthPole.Core.Games;
using NorthPole.Core.Games.FamilyTree;
using NorthPole.Core.Players;
using NorthPole.Core.Rooms;
using NorthPole.Core.Tests.Support;

namespace NorthPole.Core.Tests.Games;

public class FamilyTreeTests
{
    private const string Game = FamilyTreeGame.GameId;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly FakeClock _clock = new();
    private readonly Room _room;
    private readonly Player _hal, _bo, _cy;

    public FamilyTreeTests()
    {
        _room = new Room("TEST", GameCatalog.CreateDefault(), _clock, new EmptyContent(), random: new Random(5), edition: EditionCatalog.Shared.Get("party-night"));
        _hal = _room.Join("Hal", null).Player!;
        _bo = _room.Join("Bo", null).Player!;
        _cy = _room.Join("Cy", null).Player!;
        Assert.Null(_room.ChooseOccasion(_hal.Id, "reunion"));
    }

    private static List<FamilyFact> Facts(int n) => Enumerable.Range(1, n).Select(i => new FamilyFact($"Question-{i}?", $"Right-{i}", $"Wrong-{i}a", $"Wrong-{i}b")).ToList();
    private static JsonElement Json(object? view) => JsonSerializer.SerializeToElement(view, Web);
    private JsonElement Phone(Player p) => Json(_room.PlayerView(p.Id));
    private JsonElement Round(Player p) => Phone(p).GetProperty("round");
    private JsonElement Tv => Json(_room.HostView());
    private void Wait(double s) { for (var i = 0; i < s * 10; i++) { _clock.Advance(0.1); _room.Tick(); } }

    private void Start(int facts = 3)
    {
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(facts)));
        Assert.Null(_room.Configure(_hal.Id, [Game], null));
        Assert.Null(_room.StartGame(_hal.Id));
        Assert.Null(_room.Advance(_hal.Id));
        Assert.Equal(RoomStage.Playing, _room.Stage);
    }

    /// <summary>Answers the current question, right or wrong.</summary>
    private void Answer(Player p, bool right)
    {
        var choices = Round(p).GetProperty("choices").EnumerateArray().Select(c => c.GetString()!).ToList();
        _room.PlayerAction(p.Id, "answer", Json(new { choice = choices.FindIndex(c => c.StartsWith("Right") == right) }));
    }

    [Fact]
    public void Right_answers_score_and_the_quizmaster_earns_their_share()
    {
        Start();
        Answer(_bo, right: true);
        Assert.Equal("question", Tv.GetProperty("phase").GetString());
        Answer(_cy, right: false);
        Assert.Equal("reveal", Tv.GetProperty("phase").GetString()); // nobody waits for the quizmaster
        Assert.Equal((100, 200, 0), (_hal.Score, _bo.Score, _cy.Score));
        Assert.Equal(100, Round(_hal).GetProperty("points").GetInt32());
    }

    [Fact]
    public void The_quizmaster_cannot_answer_and_an_answer_is_final()
    {
        Start();
        Assert.True(Round(_hal).GetProperty("isQuizmaster").GetBoolean());
        Answer(_hal, right: true);
        Assert.Empty(Tv.GetProperty("round").GetProperty("answered").EnumerateArray());
        Answer(_bo, right: false);
        Answer(_bo, right: true);
        foreach (var junk in new object[] { new { }, new { choice = -1 }, new { choice = 3 }, new { choice = "x" } }) _room.PlayerAction(_cy.Id, "answer", Json(junk));
        Assert.Single(Tv.GetProperty("round").GetProperty("answered").EnumerateArray());
        Answer(_cy, right: true);
        Assert.Equal((100, 0, 200), (_hal.Score, _bo.Score, _cy.Score));
    }

    [Fact]
    public void Nobody_else_is_sent_the_answer_before_the_reveal()
    {
        Start();
        Assert.Equal(JsonValueKind.Null, Tv.GetProperty("round").GetProperty("correct").ValueKind);
        Assert.Equal(JsonValueKind.Null, Round(_bo).GetProperty("correct").ValueKind);
        Assert.Equal(JsonValueKind.Number, Round(_hal).GetProperty("correct").ValueKind); // they wrote it
        Wait(FamilyTreeGame.QuestionSeconds + 0.2);
        Assert.Equal(JsonValueKind.Number, Tv.GetProperty("round").GetProperty("correct").ValueKind);
    }

    [Fact]
    public void Only_the_authors_phone_gets_the_facts_in_the_lobby()
    {
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(4)));
        Assert.Equal(4, Phone(_hal).GetProperty("familyFacts").GetProperty("facts").GetArrayLength());
        Assert.DoesNotContain("Right-1", Tv.GetRawText());
        Assert.DoesNotContain("Question-1", Phone(_bo).GetRawText());

        // The host's phone locks, so Bo becomes host: Bo learns there are facts, not what they are.
        _room.SetConnected(_hal.Id, false);
        var family = Phone(_bo).GetProperty("familyFacts");
        Assert.Equal((4, "Hal", JsonValueKind.Null), (family.GetProperty("count").GetInt32(), family.GetProperty("by").GetString(), family.GetProperty("facts").ValueKind));
        Assert.DoesNotContain("Question-1", Phone(_bo).GetRawText());
        Assert.Contains("Hal", _room.SetFamilyFacts(_bo.Id, Facts(3))); // and can't replace them
    }

    [Fact]
    public void If_the_author_is_gone_everyone_else_plays_without_a_quizmaster()
    {
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(3)));
        Assert.Null(_room.Configure(_hal.Id, [Game], null));
        Assert.Null(_room.StartGame(_hal.Id));
        _room.SetConnected(_hal.Id, false);
        Assert.Null(_room.Advance(_bo.Id));
        Assert.Equal(JsonValueKind.Null, Tv.GetProperty("round").GetProperty("quizmaster").ValueKind);
        Answer(_bo, true);
        Answer(_cy, true);
        Assert.Equal((0, 200, 200), (_hal.Score, _bo.Score, _cy.Score));

        _room.Join("Hal", null, _hal.Token); // back again: still knows the answers, so still can't answer
        Wait(FamilyTreeGame.RevealSeconds + 0.2);
        Answer(_hal, true);
        Assert.Empty(Tv.GetProperty("round").GetProperty("answered").EnumerateArray());
    }

    [Fact]
    public void Asks_each_fact_once_and_ends()
    {
        Start(5);
        var asked = new List<string>();
        while (_room.Stage == RoomStage.Playing)
        {
            asked.Add(Tv.GetProperty("round").GetProperty("prompt").GetString()!);
            Wait(FamilyTreeGame.QuestionSeconds + FamilyTreeGame.RevealSeconds + 0.4);
            Assert.True(asked.Count <= 5);
        }
        Assert.Equal(5, asked.Distinct().Count());
        Assert.Equal(0, _hal.Score); // nobody answered
    }

    [Fact]
    public void Offered_only_at_a_reunion_with_enough_facts()
    {
        bool Listed() => Phone(_hal).GetProperty("catalog").EnumerateArray().Any(g => g.GetProperty("id").GetString() == Game);
        Assert.False(Listed());
        Assert.NotNull(_room.Configure(_hal.Id, [Game], null));
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(Room.MinFacts - 1)));
        Assert.False(Listed());

        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(Room.MinFacts)));
        Assert.True(Listed());
        Assert.Contains(Game, _room.Playlist); // an untouched line-up gains it

        Assert.Null(_room.ChooseOccasion(_hal.Id, "birthday"));
        Assert.False(Listed());
        Assert.DoesNotContain(Game, _room.Playlist);
        Assert.Null(_room.ChooseOccasion(_hal.Id, "reunion"));
        Assert.Contains(Game, _room.Playlist); // the facts were kept

        Assert.Null(_room.Configure(_hal.Id, [Game, "hot-take"], null));
        Assert.Null(_room.ChooseOccasion(_hal.Id, "game-night"));
        Assert.Equal(["hot-take"], _room.Playlist); // the host's own line-up only loses it
        Assert.Null(_room.ChooseOccasion(_hal.Id, "reunion"));
        Assert.Null(_room.SetFamilyFacts(_hal.Id, []));
        Assert.False(Listed());
    }

    [Fact]
    public void Refuses_the_wrong_person_time_or_occasion()
    {
        Assert.NotNull(_room.SetFamilyFacts(_bo.Id, Facts(3)));
        Assert.NotNull(_room.SetFamilyFacts(Guid.NewGuid(), Facts(3)));
        Assert.Null(_room.ChooseOccasion(_hal.Id, "game-night"));
        Assert.NotNull(_room.SetFamilyFacts(_hal.Id, Facts(3)));
        Assert.Null(_room.ChooseOccasion(_hal.Id, "reunion"));
        Start();
        Assert.NotNull(_room.SetFamilyFacts(_hal.Id, Facts(4)));
        Assert.Equal(3, _room.ExportState().FamilyFacts.Count);
    }

    [Theory]
    [InlineData("", "Secret-a", "b", "c", "Fact 2 needs")]
    [InlineData("Secret-q", "a", "   ", "c", "Fact 2 needs")]
    [InlineData("Secret-q", "a", "b", "\n\t", "Fact 2 needs")]
    [InlineData("Secret-q", "Secret-a", "secret-A ", "c", "Fact 2 has the same answer")]
    public void Refuses_a_broken_fact_without_quoting_it(string q, string a, string w1, string w2, string error)
    {
        var problem = _room.SetFamilyFacts(_hal.Id, [Facts(1)[0], new(q, a, w1, w2)]);
        Assert.StartsWith(error, problem);
        Assert.DoesNotContain("secret", problem, StringComparison.OrdinalIgnoreCase); // refusals are logged
        Assert.Empty(_room.ExportState().FamilyFacts);
    }

    [Fact]
    public void Too_many_facts_are_refused_and_long_ones_are_cut()
    {
        Assert.NotNull(_room.SetFamilyFacts(_hal.Id, Facts(Room.MaxFacts + 1)));
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(Room.MaxFacts)));
        var party = string.Concat(Enumerable.Repeat("👨‍👩‍👧‍👦", 500));
        Assert.Null(_room.SetFamilyFacts(_hal.Id, [new(new string('q', 5000), party, "b\u0000\r\nb", "c")]));
        var saved = Assert.Single(_room.ExportState().FamilyFacts);
        Assert.Equal(Room.MaxFactQuestion, saved.Question.Length);
        Assert.InRange(saved.Answer.Length, 1, Room.MaxFactAnswer);
        Assert.StartsWith(saved.Answer, party);
        Assert.Equal(0, saved.Answer.Length % "👨‍👩‍👧‍👦".Length); // no emoji cut in half
        Assert.Equal("b b", saved.Wrong1);
    }

    [Fact]
    public void Facts_survive_a_restart_and_go_when_their_author_is_removed()
    {
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(3)));
        var json = JsonSerializer.Serialize(_room.ExportState(), Web);
        var back = Room.Restore(JsonSerializer.Deserialize<RoomState>(json, Web)!, GameCatalog.CreateDefault(), _clock, new EmptyContent());
        Assert.Equal(Facts(3), back.ExportState().FamilyFacts);
        Assert.Contains(Game, back.Playlist);

        back.Join("Bo", null, _bo.Token); // Bo is host while Hal is away
        Assert.True(back.Kick(_bo.Id, _hal.Id));
        Assert.Empty(back.ExportState().FamilyFacts);
        Assert.DoesNotContain(Game, back.Playlist);
    }

    [Fact]
    public void Another_party_never_gets_these_facts()
    {
        Assert.Null(_room.SetFamilyFacts(_hal.Id, Facts(3)));
        var other = new Room("ELSE", GameCatalog.CreateDefault(), _clock, new EmptyContent(), edition: EditionCatalog.Shared.Get("party-night"));
        var ann = other.Join("Ann", null).Player!;
        Assert.Null(other.ChooseOccasion(ann.Id, "reunion"));
        Assert.Equal(0, Json(other.PlayerView(ann.Id)).GetProperty("familyFacts").GetProperty("count").GetInt32());
        Assert.DoesNotContain(GameCatalog.CreateDefault().ContentTypes, g => g.Id == Game); // not in the shared questions
    }
}
