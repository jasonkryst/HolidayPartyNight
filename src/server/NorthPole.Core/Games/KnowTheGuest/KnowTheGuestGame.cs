using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Players;
using NorthPole.Core.Text;

namespace NorthPole.Core.Games.KnowTheGuest;

/// <summary>
/// How well does everyone know the guest of honor? The guest answers a short question about
/// themselves while everyone else types what they think the guest will say. Spelling is forgiven.
/// Content: Prompt = a topic that reads right for both ("Favourite pizza topping").
/// Scoring: a match = 200. The guest earns up to 200 a question, by the share of people who matched,
/// so they keep pace with the best guesser whatever the size of the party.
/// </summary>
public sealed class KnowTheGuestGame : GameModule
{
    public const string GameId = "know-the-guest";
    public const double AnswerSeconds = 30;
    public const double RevealSeconds = 9;
    public const int MaxLength = 40;
    public const int MatchPoints = 200;

    public static readonly GameSetting[] Tunables =
    [
        new("questions", "Questions", 8, 3, 12),
        new("seconds", "Seconds to answer", (int)AnswerSeconds, 10, 60, "s"),
    ];

    public override IReadOnlyList<GameSetting> Settings => Tunables;

    private List<ContentItem> _questions = [];
    private int _index = -1;
    private Player? _guest;
    private string? _truth;
    private readonly Dictionary<Guid, string> _guesses = [];
    private HashSet<Guid> _right = [];
    private int _guestPoints;

    public override GameInfo Info { get; } = new(
        GameId, "Know the Guest", "👑", "How well do you really know them?",
        [
            "The guest of honor answers quick questions about themselves in secret.",
            "Everyone else types what they think the guest will say.",
            "Match for points! The guest scores too, for every friend who gets it right.",
        ],
        MinPlayers: 2, ApproxMinutes: 5, NeedsGuest: true);

    public override ContentNeed? ContentNeeded(int players, Func<string, int> setting) => new(GameId, setting("questions"));

    public override void Start()
    {
        // The guest may have left, or lost the crown, since this game was picked: someone here steps in.
        _guest = Ctx.Guest is { Connected: true } g && Ctx.IsParticipant(g) ? g : StandIn();
        _questions = Ctx.DrawContent(GameId, Setting("questions")).ToList();
        Next();
    }

    private Player? StandIn()
    {
        var here = Ctx.ConnectedPlayers.ToList();
        if (here.Count == 0) here = Ctx.Players.ToList();
        return here.Count == 0 ? null : here[Ctx.Random.Next(here.Count)];
    }

    private void Next()
    {
        _index++;
        _truth = null;
        _guesses.Clear();
        _right = [];
        _guestPoints = 0;
        if (_guest is null || _index >= _questions.Count) { Finish(); return; }
        SetPhase("answer", Setting("seconds"));
        Ctx.Cue("question");
    }

    private bool HasAnswered(Player p) => p.Id == _guest?.Id ? _truth is not null : _guesses.ContainsKey(p.Id);

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (Phase != "answer" || action != "answer") return;
        var text = GetString(data, "text", MaxLength);
        if (string.IsNullOrWhiteSpace(text)) return;
        if (player.Id == _guest?.Id) _truth = text; else _guesses[player.Id] = text!;
        Ctx.Cue("lock");
        Ctx.MarkDirty();
        if (Ctx.ConnectedPlayers.All(HasAnswered)) EndPhaseEarly();
    }

    /// <summary>
    /// Same answer, forgiving typos and extra words on either side ("lasagne" / "my mum's lasagne").
    /// Numbers must be exact (1994 isn't 1995), and so must answers with no letters at all (emoji).
    /// </summary>
    public static bool Matches(string truth, string guess)
    {
        if (truth.Trim() == guess.Trim()) return true;
        if (!truth.Where(char.IsDigit).SequenceEqual(guess.Where(char.IsDigit))) return false;
        return AnswerMatcher.IsMatch(guess, [truth]) || AnswerMatcher.IsMatch(truth, [guess]);
    }

    protected override void OnPhaseTimeout()
    {
        if (Phase != "answer") { Next(); return; }
        if (_truth is { } truth)
        {
            _right = _guesses.Where(g => Matches(truth, g.Value)).Select(g => g.Key).ToHashSet();
            foreach (var id in _right) Ctx.Award(P(id), MatchPoints, "knew-guest");
            // Friends who were here to guess, whether or not they did.
            var friends = Ctx.Players.Count(p => p.Id != _guest!.Id && (p.Connected || _guesses.ContainsKey(p.Id)));
            _guestPoints = friends == 0 ? 0 : (int)Math.Round((double)MatchPoints * _right.Count / friends / 10) * 10;
            Ctx.Award(_guest!, _guestPoints, "well-known");
        }
        SetPhaseExact("reveal", RevealSeconds);
        Ctx.Cue("reveal");
    }

    private Player P(Guid id) => Ctx.Players.First(p => p.Id == id);

    private bool Playing => _guest is not null && _index >= 0 && _index < _questions.Count;

    public override object HostView() => !Playing ? new { } : new
    {
        index = _index,
        total = _questions.Count,
        prompt = _questions[_index].Prompt,
        guest = Who(_guest!),
        answered = Ctx.Players.Where(HasAnswered).Select(p => p.Id),
        // Nothing anyone typed leaves the server before the reveal.
        truth = Phase == "reveal" ? _truth : null,
        guesses = Phase != "reveal" ? null : _guesses
            .OrderByDescending(g => _right.Contains(g.Key))
            .Select(g => new { player = Who(P(g.Key)), text = g.Value, right = _right.Contains(g.Key) }),
    };

    public override object PlayerView(Player player)
    {
        if (!Playing) return new { };
        var isGuest = player.Id == _guest!.Id;
        var revealing = Phase == "reveal";
        return new
        {
            index = _index,
            total = _questions.Count,
            prompt = _questions[_index].Prompt,
            guest = Who(_guest),
            isGuest,
            maxLength = MaxLength,
            myAnswer = isGuest ? _truth : _guesses.GetValueOrDefault(player.Id),
            truth = revealing ? _truth : null,
            right = revealing && _right.Contains(player.Id),
            rightCount = revealing ? _right.Count : 0,
            points = !revealing ? 0 : isGuest ? _guestPoints : _right.Contains(player.Id) ? MatchPoints : 0,
        };
    }
}
