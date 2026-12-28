using System.Globalization;
using NorthPole.Core.Games.FamilyTree;
using NorthPole.Core.Players;

namespace NorthPole.Core.Rooms;

/// <summary>
/// Family facts for a Reunion's Family Tree quiz, typed by the host in the lobby. They belong to this
/// party alone: kept in the room and its saved copy, never in the shared questions. Until the quiz asks
/// one, only its author's phone is sent it. Refusals are logged, so they must never quote a fact.
/// </summary>
public sealed partial class Room
{
    public const int MaxFacts = 12;
    /// <summary>The quiz is offered once there are this many.</summary>
    public const int MinFacts = 3;
    public const int MaxFactQuestion = 100;
    public const int MaxFactAnswer = 40;

    private List<FamilyFact> _facts = [];
    private Guid? _factsAuthor;

    private Player? FactsAuthor => _factsAuthor is { } id ? _players.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>The host's facts replace any they saved before (none = delete them). Returns an error, or null.</summary>
    public string? SetFamilyFacts(Guid byPlayer, IReadOnlyList<FamilyFact> facts)
    {
        lock (_sync)
        {
            Touch();
            if (HeadElf()?.Id != byPlayer) return $"Only the {Host} can add family facts.";
            if (Stage != RoomStage.Lobby) return "Family facts can only change in the lobby.";
            if (Occasion is not { FamilyFacts: true }) return "Family facts are for a Reunion.";
            if (_facts.Count > 0 && FactsAuthor is { } author && author.Id != byPlayer) return $"{author.Name} has already added the family facts.";
            if (facts.Count > MaxFacts) return $"That's too many. The most is {MaxFacts}.";

            var clean = new List<FamilyFact>();
            foreach (var (f, n) in facts.Select((f, i) => (f, i + 1)))
            {
                var fact = new FamilyFact(Clip(f.Question, MaxFactQuestion), Clip(f.Answer, MaxFactAnswer), Clip(f.Wrong1, MaxFactAnswer), Clip(f.Wrong2, MaxFactAnswer));
                if (fact.Question.Length == 0 || fact.Choices.Any(c => c.Length == 0)) return $"Fact {n} needs a question, the right answer and two wrong ones.";
                if (fact.Choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 3) return $"Fact {n} has the same answer twice.";
                clean.Add(fact);
            }

            var untouched = _playlist.SequenceEqual(LineUp());
            _facts = clean;
            _factsAuthor = clean.Count > 0 ? byPlayer : null;
            GamesFollowParty(untouched);
            MarkDirty();
            Changed();
            return null;
        }
    }

    private void ForgetFactsOf(Guid playerId)
    {
        if (_factsAuthor != playerId) return;
        _facts = [];
        _factsAuthor = null;
    }

    /// <summary>One line of plain text, cut to length without splitting an emoji.</summary>
    private static string Clip(string? text, int max)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(new string((text ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()), @"\s+", " ").Trim();
        if (s.Length <= max) return s;
        var cut = 0;
        foreach (var start in StringInfo.ParseCombiningCharacters(s)) { if (start > max) break; cut = start; }
        return s[..cut].Trim();
    }

    /// <summary>For the host's lobby. The facts themselves go only to whoever wrote them.</summary>
    private object? FamilyFactsView(Player p) => Occasion is not { FamilyFacts: true } ? null : new
    {
        count = _facts.Count,
        by = FactsAuthor is { } a && a.Id != p.Id ? a.Name : null,
        facts = _factsAuthor is null || _factsAuthor == p.Id ? _facts.Select(f => new { question = f.Question, answer = f.Answer, wrong1 = f.Wrong1, wrong2 = f.Wrong2 }) : null,
        min = MinFacts,
        max = MaxFacts,
        maxQuestion = MaxFactQuestion,
        maxAnswer = MaxFactAnswer,
    };
}
