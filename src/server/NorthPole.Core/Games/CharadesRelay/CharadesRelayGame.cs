using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Players;
using NorthPole.Core.Text;

namespace NorthPole.Core.Games.CharadesRelay;

/// <summary>
/// Act it out. The actor's phone shows a prompt; everyone else types guesses. The first right guess
/// scores for both and the next prompt appears at once, until the actor's time is up.
/// The TV shows the timer and how many guesses came in. It is never sent a prompt or a guess.
/// Content: Prompt = what to act, Alternates = other accepted guesses, Tags = "easy", "medium" or "hard".
/// Scoring: 100 easy, 150 medium, 200 hard, to the guesser and the actor alike.
/// </summary>
public sealed class CharadesRelayGame : GameModule
{
    public const string GameId = "charades-relay";
    public const double ReadySeconds = 6;
    public const double ActSeconds = 60;
    public const double RecapSeconds = 8;
    public const int MaxLength = 40;
    /// <summary>Prompts drawn per actor. They share one queue, so a quick actor can use more.</summary>
    public const int PromptsPerTurn = 8;
    public static readonly TimeSpan GuessCooldown = TimeSpan.FromMilliseconds(600);

    public static readonly GameSetting[] Tunables =
    [
        new("turns", "Actors (at most one turn per player)", 4, 1, 10),
        new("seconds", "Seconds to act", (int)ActSeconds, 30, 120, "s"),
    ];

    public override IReadOnlyList<GameSetting> Settings => Tunables;

    /// <summary>A prompt that has been acted this turn, and who got it (null = passed, or time ran out).</summary>
    private sealed record Acted(ContentItem Prompt, Player? By, int Points);

    private Queue<Player> _waiting = [];
    private Queue<ContentItem> _prompts = [];
    private int _turn = -1;
    private int _turns;
    private Player? _actor;
    private ContentItem? _prompt;
    /// <summary>Goes up with every prompt. A Pass names the prompt it was meant for.</summary>
    private int _number;
    private int _guesses;
    private readonly List<Acted> _acted = [];
    private readonly Dictionary<Guid, DateTimeOffset> _lastGuess = [];
    private readonly Dictionary<Guid, string> _feedback = [];

    public override GameInfo Info { get; } = new(
        GameId, "Charades Relay", "🎭", "Act it out. No talking!",
        [
            "One player gets a secret prompt on their phone and acts it out. No words, no sounds!",
            "Everyone else types guesses. The first right one scores, and so does the actor.",
            "Then it's straight on to the next prompt, until time runs out.",
        ],
        MinPlayers: 3, ApproxMinutes: 6);

    public override ContentNeed? ContentNeeded(int players, Func<string, int> setting) => new(GameId, Math.Min(setting("turns"), players) * PromptsPerTurn);

    public override void Start()
    {
        _turns = Math.Min(Setting("turns"), Ctx.Players.Count);
        // Everyone waits in line, so a player whose phone is gone can be passed over.
        _waiting = new(Ctx.Players.OrderBy(_ => Ctx.Random.Next()));
        _prompts = new(Ctx.DrawContent(GameId, _turns * PromptsPerTurn));
        NextTurn();
    }

    private void NextTurn()
    {
        _turn++;
        _actor = null;
        _prompt = null;
        _guesses = 0;
        _acted.Clear();
        _feedback.Clear();
        while (_actor is null && _waiting.TryDequeue(out var next))
            if (next.Connected) _actor = next;
        if (_actor is null || _turn >= _turns || _prompts.Count == 0) { Finish(); return; }
        SetPhaseExact("ready", ReadySeconds);
        Ctx.Cue("question");
    }

    /// <summary>The next prompt, or the end of the turn when there are none left.</summary>
    private void NextPrompt()
    {
        _number++;
        if (_prompts.TryDequeue(out _prompt)) Ctx.MarkDirty();
        else EndTurn();
    }

    private void EndTurn()
    {
        if (_prompt is not null) _acted.Add(new Acted(_prompt, null, 0));
        _prompt = null;
        SetPhaseExact("recap", RecapSeconds);
        Ctx.Cue("reveal");
    }

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (Phase != "act" || _prompt is null) return;
        var isActor = player.Id == _actor?.Id;
        switch (action)
        {
            case "pass" when isActor && GetInt(data, "number") == _number:
                _acted.Add(new Acted(_prompt, null, 0));
                NextPrompt();
                break;
            case "guess" when !isActor:
                SubmitGuess(player, GetString(data, "text", MaxLength));
                break;
        }
    }

    private static IEnumerable<string> Accepted(ContentItem prompt) => prompt.Alternates.Prepend(prompt.Prompt);

    private static int PointsFor(ContentItem prompt) =>
        prompt.Tags.Contains("easy", StringComparer.OrdinalIgnoreCase) ? 100
        : prompt.Tags.Contains("hard", StringComparer.OrdinalIgnoreCase) ? 200 : 150;

    private void SubmitGuess(Player player, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (_lastGuess.TryGetValue(player.Id, out var last) && Ctx.Now - last < GuessCooldown) return;
        _lastGuess[player.Id] = Ctx.Now;
        _guesses++;
        Ctx.MarkDirty();

        if (AnswerMatcher.IsMatch(text, Accepted(_prompt!)))
        {
            var points = PointsFor(_prompt!);
            Ctx.Award(player, points, "charades-guess");
            Ctx.Award(_actor!, points, "charades-act");
            _acted.Add(new Acted(_prompt!, player, points));
            _feedback.Clear(); // it was about the last prompt
            _feedback[player.Id] = "correct";
            Ctx.Cue("correct");
            NextPrompt();
        }
        // Someone else got there first, while this guess was being typed.
        else if (_acted.LastOrDefault() is { By: { } by } done && by.Id != player.Id && AnswerMatcher.IsMatch(text, Accepted(done.Prompt))) _feedback[player.Id] = "beaten";
        else _feedback[player.Id] = AnswerMatcher.IsClose(text, Accepted(_prompt!)) ? "close" : "wrong";
    }

    protected override void OnPhaseTimeout()
    {
        switch (Phase)
        {
            case "ready":
                SetPhase("act", Setting("seconds"));
                Ctx.Cue("go");
                NextPrompt();
                break;
            case "act": EndTurn(); break;
            default: NextTurn(); break;
        }
    }

    /// <summary>Only counts and faces: no prompt or guess may reach the TV, in any phase.</summary>
    public override object HostView() => new
    {
        turn = _turn,
        turns = _turns,
        actor = _actor is null ? null : Who(_actor),
        guesses = _guesses,
        solved = _acted.Where(a => a.By is not null).Select(a => new { player = Who(a.By!), points = a.Points }),
        actorPoints = _acted.Sum(a => a.Points),
    };

    public override object PlayerView(Player player)
    {
        var isActor = player.Id == _actor?.Id;
        return new
        {
            turn = _turn,
            turns = _turns,
            actor = _actor is null ? null : Who(_actor),
            isActor,
            maxLength = MaxLength,
            prompt = isActor ? _prompt?.Prompt : null,
            points = isActor && _prompt is not null ? PointsFor(_prompt) : 0,
            number = isActor ? _number : 0,
            feedback = _feedback.GetValueOrDefault(player.Id),
            solvedCount = _acted.Count(a => a.By is not null),
            turnPoints = _acted.Where(a => isActor || a.By?.Id == player.Id).Sum(a => a.Points),
            recap = Phase == "recap" ? _acted.Select(a => new { prompt = a.Prompt.Prompt, by = a.By is null ? null : Who(a.By) }) : null,
        };
    }
}
