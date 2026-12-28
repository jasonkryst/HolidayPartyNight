using System.Text.Json;
using NorthPole.Core.Players;

namespace NorthPole.Core.Games.FamilyTree;

/// <summary>
/// A quiz about this family, from the facts the host typed in the lobby (<see cref="RoundContext.FamilyFacts"/>).
/// Whoever wrote them knows the answers, so they are the quizmaster: they never answer.
/// Scoring: right = 200. The quizmaster earns up to 200 a question, by the share of people who got it right.
/// </summary>
public sealed class FamilyTreeGame : GameModule
{
    public const string GameId = "family-tree";
    public const double QuestionSeconds = 25;
    public const double RevealSeconds = 8;
    public const int RightPoints = 200;

    public static readonly GameSetting[] Tunables =
    [
        new("questions", "Questions (at most one per fact)", Rooms.Room.MaxFacts, Rooms.Room.MinFacts, Rooms.Room.MaxFacts),
        new("seconds", "Seconds to answer", (int)QuestionSeconds, 10, 60, "s"),
    ];

    public override IReadOnlyList<GameSetting> Settings => Tunables;

    private sealed record Question(string Prompt, string[] Choices, int Correct);

    private List<Question> _questions = [];
    private int _index = -1;
    private Player? _author;
    private readonly Dictionary<Guid, int> _answers = [];
    private int _authorPoints;

    public override GameInfo Info { get; } = new(
        GameId, "Family Tree", "🌳", "How well do you know your own family?",
        [
            "Every question is about this family.",
            "Pick the right answer on your phone. No rush: there are no points for speed.",
            "Whoever wrote the questions is the quizmaster, and scores when you get them right.",
        ],
        MinPlayers: 2, ApproxMinutes: 5, UsesContent: false, NeedsFacts: true);

    public override void Start()
    {
        _author = Ctx.FactsAuthor;
        _questions = Ctx.FamilyFacts.OrderBy(_ => Ctx.Random.Next()).Take(Setting("questions")).Select(f =>
        {
            var choices = f.Choices.OrderBy(_ => Ctx.Random.Next()).ToArray();
            return new Question(f.Question, choices, Array.IndexOf(choices, f.Answer));
        }).ToList();
        Next();
    }

    private void Next()
    {
        _index++;
        _answers.Clear();
        _authorPoints = 0;
        if (_index >= _questions.Count) { Finish(); return; }
        SetPhase("question", Setting("seconds"));
        Ctx.Cue("question");
    }

    private bool IsAuthor(Player p) => p.Id == _author?.Id;

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (action != "answer" || Phase != "question" || IsAuthor(player) || _answers.ContainsKey(player.Id)) return;
        if (GetInt(data, "choice") is not { } choice || choice < 0 || choice >= _questions[_index].Choices.Length) return;
        _answers[player.Id] = choice;
        Ctx.Cue("lock");
        Ctx.MarkDirty();
        if (Ctx.ConnectedPlayers.All(p => IsAuthor(p) || _answers.ContainsKey(p.Id))) EndPhaseEarly();
    }

    protected override void OnPhaseTimeout()
    {
        if (Phase != "question") { Next(); return; }
        var right = Ctx.Players.Where(IsRight).ToList();
        foreach (var p in right) Ctx.Award(p, RightPoints, "family-tree");
        if (_author is { Connected: true })
        {
            var family = Ctx.Players.Count(p => !IsAuthor(p) && (p.Connected || _answers.ContainsKey(p.Id)));
            _authorPoints = family == 0 ? 0 : (int)Math.Round((double)RightPoints * right.Count / family / 10) * 10;
            Ctx.Award(_author, _authorPoints, "quizmaster");
        }
        SetPhaseExact("reveal", RevealSeconds);
        Ctx.Cue("reveal");
    }

    private bool IsRight(Player p) => _answers.TryGetValue(p.Id, out var a) && a == _questions[_index].Correct;

    private bool Playing => _index >= 0 && _index < _questions.Count;

    public override object HostView()
    {
        if (!Playing) return new { };
        var q = _questions[_index];
        var revealing = Phase == "reveal";
        return new
        {
            index = _index,
            total = _questions.Count,
            prompt = q.Prompt,
            choices = q.Choices,
            quizmaster = _author is { Connected: true } ? Who(_author) : null,
            answered = _answers.Keys,
            players = Ctx.ConnectedPlayers.Count(p => !IsAuthor(p)),
            correct = revealing ? q.Correct : (int?)null,
            results = revealing ? Ctx.Players.Where(p => _answers.ContainsKey(p.Id)).Select(p => new { player = Who(p), choice = _answers[p.Id] }) : null,
        };
    }

    public override object PlayerView(Player player)
    {
        if (!Playing) return new { };
        var q = _questions[_index];
        var revealing = Phase == "reveal";
        var isAuthor = IsAuthor(player);
        return new
        {
            index = _index,
            total = _questions.Count,
            prompt = q.Prompt,
            choices = q.Choices,
            isQuizmaster = isAuthor,
            myChoice = _answers.TryGetValue(player.Id, out var a) ? a : (int?)null,
            // The quizmaster wrote it, so they may see the answer from the start.
            correct = revealing || isAuthor ? q.Correct : (int?)null,
            answeredCount = _answers.Count,
            points = !revealing ? 0 : isAuthor ? _authorPoints : IsRight(player) ? RightPoints : 0,
        };
    }
}
