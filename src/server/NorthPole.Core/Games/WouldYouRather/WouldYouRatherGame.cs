using System.Text.Json;
using NorthPole.Core.Content;
using NorthPole.Core.Players;

namespace NorthPole.Core.Games.WouldYouRather;

/// <summary>
/// Pick one of two options, and predict which one most of the room picks.
/// Content: Prompt = option A, Answer = option B, Note = optional aside shown at the reveal.
/// Scoring: a correct prediction of the majority = 300; +200 more if you knew your own pick would lose
/// (you picked the minority side and still called the majority). A tie: every prediction gets 150.
/// </summary>
public sealed class WouldYouRatherGame : GameModule
{
    public const string GameId = "would-you-rather";
    public const int CorrectPoints = 300;
    public const int SelfAwarePoints = 200;
    public const int TiePoints = 150;
    public const double RevealSeconds = 9;

    public static readonly GameSetting[] Tunables =
    [
        new("questions", "Dilemmas", 6, 3, 10),
        new("seconds", "Seconds to pick and predict", 20, 10, 60, "s"),
    ];

    public override IReadOnlyList<GameSetting> Settings => Tunables;

    public override GameInfo Info { get; } = new(
        GameId, "Would You Rather", "⚖️", "Pick a side. Then call the crowd.",
        [
            "Two choices. Pick the one you'd rather.",
            "Then guess which one most people picked.",
            "Called it? Points! Knew you'd be outvoted and still called it? Bonus points!",
        ],
        MinPlayers: 2, ApproxMinutes: 3);

    private sealed record Vote(int Pick, int Predict);
    public sealed record Result(Guid PlayerId, int Pick, int Predict, int Points, bool SelfAware);

    private List<ContentItem> _items = [];
    private int _index = -1;
    private readonly Dictionary<Guid, Vote> _votes = [];
    private List<Result> _results = [];
    /// <summary>0 or 1 at the reveal, or -1 for a tie.</summary>
    private int _majority = -1;

    public override ContentNeed? ContentNeeded(int players, Func<string, int> setting) => new(GameId, setting("questions"));

    public override void Start()
    {
        _items = Ctx.DrawContent(GameId, Setting("questions")).Where(i => !string.IsNullOrWhiteSpace(i.Answer)).ToList();
        Next();
    }

    private void Next()
    {
        _index++;
        _votes.Clear();
        _results = [];
        _majority = -1;
        if (_index >= _items.Count) { Finish(); return; }
        SetPhase("choose", Setting("seconds"));
        Ctx.Cue("question");
    }

    public override void OnAction(Player player, string action, JsonElement data)
    {
        if (action != "vote" || Phase != "choose") return;
        var pick = GetInt(data, "pick");
        var predict = GetInt(data, "predict");
        if (pick is not (0 or 1) || predict is not (0 or 1)) return;
        var first = !_votes.ContainsKey(player.Id);
        _votes[player.Id] = new Vote(pick.Value, predict.Value);
        if (first) Ctx.Cue("lock");
        Ctx.MarkDirty();
        if (Ctx.ConnectedPlayers.All(p => _votes.ContainsKey(p.Id))) EndPhaseEarly();
    }

    protected override void OnPhaseTimeout()
    {
        if (Phase == "choose") Reveal();
        else Next();
    }

    private void Reveal()
    {
        var a = _votes.Values.Count(v => v.Pick == 0);
        var b = _votes.Count - a;
        _majority = a == b ? -1 : a > b ? 0 : 1;
        _results = _votes.Select(kv =>
        {
            var (pick, predict) = (kv.Value.Pick, kv.Value.Predict);
            if (_majority < 0) return new Result(kv.Key, pick, predict, TiePoints, false);
            var right = predict == _majority;
            var selfAware = right && pick != _majority;
            return new Result(kv.Key, pick, predict, (right ? CorrectPoints : 0) + (selfAware ? SelfAwarePoints : 0), selfAware);
        }).ToList();
        foreach (var r in _results) Ctx.Award(Ctx.Players.First(p => p.Id == r.PlayerId), r.Points, "would-you-rather");
        SetPhaseExact("reveal", RevealSeconds);
        Ctx.Cue("drumroll");
    }

    private string[] Options(ContentItem i) => [i.Prompt, i.Answer!];

    public override object HostView()
    {
        if (_index < 0 || _index >= _items.Count) return new { };
        var item = _items[_index];
        var revealing = Phase == "reveal";
        return new
        {
            index = _index,
            total = _items.Count,
            options = Options(item),
            answered = _votes.Keys,
            majority = revealing ? _majority : (int?)null,
            note = revealing ? item.Note : null,
            results = revealing
                ? _results.Select(r => new { player = Who(Ctx.Players.First(p => p.Id == r.PlayerId)), pick = r.Pick, predict = r.Predict, points = r.Points, selfAware = r.SelfAware })
                : null,
        };
    }

    public override object PlayerView(Player player)
    {
        if (_index < 0 || _index >= _items.Count) return new { };
        var revealing = Phase == "reveal";
        var vote = _votes.GetValueOrDefault(player.Id);
        var mine = _results.FirstOrDefault(r => r.PlayerId == player.Id);
        return new
        {
            index = _index,
            total = _items.Count,
            options = Options(_items[_index]),
            myPick = vote?.Pick,
            myPredict = vote?.Predict,
            majority = revealing ? _majority : (int?)null,
            counts = revealing ? new[] { _votes.Values.Count(v => v.Pick == 0), _votes.Values.Count(v => v.Pick == 1) } : null,
            points = mine?.Points ?? 0,
            selfAware = mine?.SelfAware ?? false,
        };
    }
}
